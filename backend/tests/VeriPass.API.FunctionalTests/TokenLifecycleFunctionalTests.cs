using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using Microsoft.IdentityModel.Tokens;
using VeriPass.Application.Auth;
using VeriPass.Domain.Enums;

namespace VeriPass.API.FunctionalTests;

public class TokenLifecycleFunctionalTests : IClassFixture<VeriPassApiFactory>
{
    private readonly HttpClient _client;

    public TokenLifecycleFunctionalTests(VeriPassApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    private async Task<AuthResponseDto> RegisterFreshUserAsync()
    {
        var email = $"token-test-{Guid.NewGuid():N}@veripass.in";
        var response = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterCommand(
            email,
            "Password@123",
            "Test",
            "User",
            $"Test Org {Guid.NewGuid():N}",
            OrganizationType.SUPPLIER,
            "9876543210"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await response.Content.ReadFromJsonAsync<AuthResponseDto>();
        payload.Should().NotBeNull();
        return payload!;
    }

    [Fact]
    public async Task FullTokenLifecycle_RegisterAccessMeRefreshAndReuseDetection_ShouldWorkEndToEnd()
    {
        var auth = await RegisterFreshUserAsync();
        auth.AccessToken.Should().NotBeNullOrWhiteSpace();
        auth.RefreshToken.Should().NotBeNullOrWhiteSpace();

        // 1. Access protected endpoint with valid access token
        using (var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me"))
        {
            meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
            var meResp = await _client.SendAsync(meReq);
            meResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var user = await meResp.Content.ReadFromJsonAsync<UserDto>();
            user!.Email.Should().Be(auth.Email);
        }

        // 2. Rotate refresh token
        var refreshResp = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = auth.RefreshToken });
        refreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotated = await refreshResp.Content.ReadFromJsonAsync<AuthResponseDto>();
        rotated.Should().NotBeNull();
        rotated!.RefreshToken.Should().NotBeNullOrWhiteSpace().And.NotBe(auth.RefreshToken);
        rotated.AccessToken.Should().NotBeNullOrWhiteSpace();

        // 3. Reusing the already-rotated old refresh token triggers reuse detection (401 + revokes active family)
        var reuseResp = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = auth.RefreshToken });
        reuseResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 4. Subsequent refresh using the rotated token must also fail because reuse revoked active tokens
        var revokedChildResp = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = rotated.RefreshToken });
        revokedChildResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_ShouldRevokeRefreshToken_AndPreventSubsequentRefresh()
    {
        var auth = await RegisterFreshUserAsync();

        using (var logoutReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout"))
        {
            logoutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
            logoutReq.Content = JsonContent.Create(new { refreshToken = auth.RefreshToken });
            var logoutResp = await _client.SendAsync(logoutReq);
            logoutResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var refreshAfterLogout = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = auth.RefreshToken });
        refreshAfterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ProtectedEndpoint_ShouldRejectDemoTamperedAndExpiredTokens()
    {
        // 1. Demo token bypass must be rejected
        using (var demoReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me"))
        {
            demoReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.demo_token");
            var demoResp = await _client.SendAsync(demoReq);
            demoResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 2. Tampered signature JWT must be rejected
        var auth = await RegisterFreshUserAsync();
        var parts = auth.AccessToken.Split('.');
        parts.Length.Should().Be(3);
        var tamperedJwt = $"{parts[0]}.{parts[1]}.invalid_tampered_signature";
        using (var tamperedReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me"))
        {
            tamperedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tamperedJwt);
            var tamperedResp = await _client.SendAsync(tamperedReq);
            tamperedResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 3. Expired JWT signed with wrong or expired lifetime must be rejected
        var wrongKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("DIFFERENT_SIGNING_SECRET_KEY_THAT_SHOULD_FAIL_VALIDATION_123!"));
        var expiredToken = new JwtSecurityToken(
            issuer: "VeriPass",
            audience: "VeriPassClients",
            claims: new[] { new Claim(JwtRegisteredClaimNames.Sub, auth.UserId.ToString()) },
            notBefore: DateTime.UtcNow.AddMinutes(-20),
            expires: DateTime.UtcNow.AddMinutes(-5),
            signingCredentials: new SigningCredentials(wrongKey, SecurityAlgorithms.HmacSha256));
        var expiredJwt = new JwtSecurityTokenHandler().WriteToken(expiredToken);

        using (var expiredReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me"))
        {
            expiredReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", expiredJwt);
            var expiredResp = await _client.SendAsync(expiredReq);
            expiredResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task SpoofedIdentityHeadersWithoutJwt_ShouldBeRejectedWith401()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        req.Headers.Add("X-User-Id", "99999999-0000-0000-0000-000000000001");
        req.Headers.Add("X-Organization-Id", "88888888-0000-0000-0000-000000000001");

        var response = await _client.SendAsync(req);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("PUT", "/api/v1/auth/profile")]
    [InlineData("POST", "/api/v1/auth/change-password")]
    [InlineData("POST", "/api/v1/auth/mfa/toggle")]
    [InlineData("POST", "/api/v1/auth/sessions/revoke")]
    public async Task SecuredAuthEndpoints_WithoutJwt_ShouldReturn401(string method, string endpoint)
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), endpoint)
        {
            Content = JsonContent.Create(new { })
        };

        var response = await _client.SendAsync(req);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RefreshEndpoint_WithEmptyToken_ShouldReturn400BadRequest()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = "" });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}

