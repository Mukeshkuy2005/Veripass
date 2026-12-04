using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using VeriPass.API.Authorization;
using VeriPass.Application.Auth;
using VeriPass.Application.Suppliers;
using VeriPass.Domain.Entities;
using VeriPass.Domain.Enums;
using VeriPass.Infrastructure.Identity;
using VeriPass.Infrastructure.Persistence;
using VeriPass.Infrastructure.Storage;
using Xunit;
using TrustScoreEntity = VeriPass.Domain.Entities.TrustScore;

namespace VeriPass.API.FunctionalTests;

public class DomainAuthorizationTests : IClassFixture<VeriPassApiFactory>
{
    private readonly VeriPassApiFactory _factory;
    private readonly HttpClient _client;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public DomainAuthorizationTests(VeriPassApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private async Task<AuthResponseDto> LoginAsync(string email, string password)
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        response.StatusCode.Should().Be(HttpStatusCode.OK, $"login for {email} should succeed");
        var auth = await response.Content.ReadFromJsonAsync<AuthResponseDto>(_jsonOptions);
        auth.Should().NotBeNull();
        return auth!;
    }

    private async Task<AuthResponseDto> RegisterAndLoginAsync(string role, string organizationType)
    {
        var email = $"{role.ToLowerInvariant()}_{Guid.NewGuid():N}@tenant-test.veripass.in";
        var password = "SecureUserPass123!";
        var regResponse = await _client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            password,
            firstName = "Test",
            lastName = role,
            organizationName = $"{role} Org {Guid.NewGuid():N}",
            organizationType,
            role
        });
        regResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        return await LoginAsync(email, password);
    }

    private string BuildCustomJwt(string roleClaimType, string roleValue, Guid? userId = null, Guid? orgId = null, string? permission = null, DateTime? expiresUtc = null)
    {
        var config = _factory.Services.GetRequiredService<IConfiguration>();
        var secret = config["Jwt:Secret"] ?? "VERIPASS_SUPER_SECURE_ENTERPRISE_JWT_SECRET_KEY_2026_INDIA_COMPLIANCE_!@#";
        var issuer = config["Jwt:Issuer"] ?? "VeriPass";
        var audience = config["Jwt:Audience"] ?? "VeriPassClients";

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, (userId ?? Guid.NewGuid()).ToString()),
            new(JwtRegisteredClaimNames.Email, $"custom_{Guid.NewGuid():N}@veripass.in"),
            new(roleClaimType, roleValue)
        };
        if (orgId.HasValue)
            claims.Add(new Claim("org_id", orgId.Value.ToString()));
        if (!string.IsNullOrWhiteSpace(permission))
            claims.Add(new Claim("permission", permission));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var expiry = expiresUtc ?? DateTime.UtcNow.AddMinutes(10);

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: expiry.AddMinutes(-20),
            expires: expiry,
            signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static HttpRequestMessage CreateAuthorizedRequest(HttpMethod method, string url, string token)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    [Theory]
    [InlineData("GET", "/api/v1/businesses/my-business")]
    [InlineData("GET", "/api/v1/businesses/11111111-1111-1111-1111-111111111111")]
    [InlineData("GET", "/api/v1/admin/users")]
    [InlineData("GET", "/api/v1/audit")]
    [InlineData("GET", "/api/v1/verifier/queue")]
    [InlineData("GET", "/api/v1/verifier/dashboard")]
    [InlineData("GET", "/api/v1/buyer/onboarding/dashboard")]
    [InlineData("GET", "/api/v1/buyer/activity")]
    [InlineData("GET", "/api/v1/shortlists")]
    [InlineData("GET", "/api/v1/relationships")]
    [InlineData("GET", "/api/v1/verification-requests")]
    [InlineData("GET", "/api/v1/organizations/11111111-1111-1111-1111-111111111111")]
    [InlineData("GET", "/api/v1/passports/11111111-1111-1111-1111-111111111111")]
    [InlineData("GET", "/api/v1/suppliers")]
    [InlineData("GET", "/api/v1/suppliers/search")]
    [InlineData("GET", "/api/v1/suppliers/11111111-1111-1111-1111-111111111111")]
    [InlineData("GET", "/api/v1/suppliers/compare?businessIds=11111111-1111-1111-1111-111111111111")]
    [InlineData("POST", "/api/v1/suppliers/compare")]
    [InlineData("GET", "/api/v1/documents/export-summary/sample")]
    [InlineData("GET", "/api/v1/documents/download/sample-key.pdf")]
    [InlineData("GET", "/api/v1/notifications")]
    [InlineData("GET", "/api/v1/admin/risk")]
    public async Task ProtectedDomainEndpoints_WithoutToken_ReturnUnauthorized(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
            request.Content = JsonContent.Create(new[] { Guid.NewGuid() });
        var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ProtectedEndpoints_WithMalformedExpiredOrWrongClaimJwt_ReturnUnauthorized()
    {
        var config = _factory.Services.GetRequiredService<IConfiguration>();
        var secret = config["Jwt:Secret"] ?? "VERIPASS_SUPER_SECURE_ENTERPRISE_JWT_SECRET_KEY_2026_INDIA_COMPLIANCE_!@#";
        var issuer = config["Jwt:Issuer"] ?? "VeriPass";
        var audience = config["Jwt:Audience"] ?? "VeriPassClients";

        string BuildToken(string signingSecret, string iss, string aud, DateTime expires)
        {
            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingSecret));
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
            var token = new JwtSecurityToken(
                issuer: iss,
                audience: aud,
                claims: new[] { new Claim(ClaimTypes.Role, "ADMIN"), new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()) },
                notBefore: expires.AddMinutes(-10),
                expires: expires,
                signingCredentials: creds);
            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        var invalidTokens = new[]
        {
            "not-a-jwt-token",
            BuildToken("WRONG_SIGNING_SECRET_KEY_THAT_SHOULD_FAIL_1234567890", issuer, audience, DateTime.UtcNow.AddMinutes(10)),
            BuildToken(secret, issuer, audience, DateTime.UtcNow.AddMinutes(-5)),
            BuildToken(secret, "UntrustedIssuer", audience, DateTime.UtcNow.AddMinutes(10)),
            BuildToken(secret, issuer, "WrongAudience", DateTime.UtcNow.AddMinutes(10)),
        };

        foreach (var token in invalidTokens)
        {
            using var req = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/verifier/queue", token);
            var response = await _client.SendAsync(req);
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            using var supReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/suppliers", token);
            var supResponse = await _client.SendAsync(supReq);
            supResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task RoleProtectedEndpoints_WithInsufficientRole_ReturnForbidden()
    {
        var supplier = await RegisterAndLoginAsync("SUPPLIER", "SUPPLIER");
        var buyer = await RegisterAndLoginAsync("BUYER", "BUYER");

        var supplierForbiddenRoutes = new[]
        {
            "/api/v1/admin/users",
            "/api/v1/audit",
            "/api/v1/verifier/queue",
            "/api/v1/verifier/dashboard",
            "/api/v1/admin/risk",
            "/api/v1/shortlists",
            "/api/v1/buyer/activity",
            "/api/v1/buyer/onboarding/dashboard",
            "/api/v1/suppliers",
            "/api/v1/suppliers/search",
            $"/api/v1/suppliers/{Guid.NewGuid()}",
            $"/api/v1/suppliers/compare?businessIds={Guid.NewGuid()}"
        };

        foreach (var route in supplierForbiddenRoutes)
        {
            using var req = CreateAuthorizedRequest(HttpMethod.Get, route, supplier.AccessToken);
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"SUPPLIER must not access {route}");
        }

        using var supPostCompareReq = CreateAuthorizedRequest(HttpMethod.Post, "/api/v1/suppliers/compare", supplier.AccessToken);
        supPostCompareReq.Content = JsonContent.Create(new[] { Guid.NewGuid() });
        (await _client.SendAsync(supPostCompareReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var buyerForbiddenRoutes = new[]
        {
            "/api/v1/admin/users",
            "/api/v1/audit",
            "/api/v1/verifier/queue",
            "/api/v1/verifier/dashboard",
            "/api/v1/businesses/my-business"
        };

        foreach (var route in buyerForbiddenRoutes)
        {
            using var req = CreateAuthorizedRequest(HttpMethod.Get, route, buyer.AccessToken);
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"BUYER must not access {route}");
        }
    }

    [Fact]
    public async Task BootstrapAdminAndVerifier_CanAccessAuthorizedRoleEndpoints()
    {
        var adminPassword = Environment.GetEnvironmentVariable("ADMIN_PASSWORD") ?? "Admin@VeriPass2026!";
        var verifierPassword = Environment.GetEnvironmentVariable("VERIFIER_PASSWORD") ?? "Verifier@VeriPass2026!";

        var admin = await LoginAsync("admin@veripass.in", adminPassword);
        foreach (var route in new[] { "/api/v1/admin/users", "/api/v1/audit", "/api/v1/verifier/queue", "/api/v1/verifier/dashboard", "/api/v1/suppliers" })
        {
            using var req = CreateAuthorizedRequest(HttpMethod.Get, route, admin.AccessToken);
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.OK, $"ADMIN should access {route}");
        }

        var verifier = await LoginAsync("verifier@veripass.in", verifierPassword);
        foreach (var route in new[] { "/api/v1/verifier/queue", "/api/v1/verifier/dashboard", "/api/v1/verifier/profile", "/api/v1/suppliers" })
        {
            using var req = CreateAuthorizedRequest(HttpMethod.Get, route, verifier.AccessToken);
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.OK, $"VERIFIER should access {route}");
        }

        using var adminUsersReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/admin/users", verifier.AccessToken);
        var adminUsersRes = await _client.SendAsync(adminUsersReq);
        adminUsersRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SupplierDiscovery_EnforcesRoleMatrix_FilterBypassProtection_OrgType_AndPanMasking()
    {
        var eligibleId = Guid.NewGuid();
        var malformedPanId = Guid.NewGuid();
        var nullPanId = Guid.NewGuid();
        var ineligibleId = Guid.NewGuid();
        var buyerOwnedBizId = Guid.NewGuid();
        var nullOrgBizId = Guid.NewGuid();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var supOrg1 = new Organization { Id = Guid.NewGuid(), Name = "Eligible Sup 1", Type = OrganizationType.SUPPLIER, Email = $"s1_{Guid.NewGuid():N}@v.in" };
            var supOrg2 = new Organization { Id = Guid.NewGuid(), Name = "Short Pan Sup", Type = OrganizationType.BOTH, Email = $"s2_{Guid.NewGuid():N}@v.in" };
            var supOrg3 = new Organization { Id = Guid.NewGuid(), Name = "Null Pan Sup", Type = OrganizationType.SUPPLIER, Email = $"s3_{Guid.NewGuid():N}@v.in" };
            var supOrg4 = new Organization { Id = Guid.NewGuid(), Name = "Ineligible Sup", Type = OrganizationType.SUPPLIER, Email = $"s4_{Guid.NewGuid():N}@v.in" };
            var buyerOrg = new Organization { Id = Guid.NewGuid(), Name = "Private Buyer Org", Type = OrganizationType.BUYER, Email = $"b1_{Guid.NewGuid():N}@v.in" };
            db.Organizations.AddRange(supOrg1, supOrg2, supOrg3, supOrg4, buyerOrg);

            var b1 = new Business { Id = eligibleId, OrganizationId = supOrg1.Id, Organization = supOrg1, LegalName = "Matrix Eligible Supplier Alpha", BusinessIdNumber = $"VP-E-{Guid.NewGuid():N}"[..16], Pan = "AABCU9603R", Gstin = "27AABCU9603R1ZM", VerificationStatus = VerificationStatus.VERIFIED };
            b1.TrustScore = new TrustScoreEntity { BusinessId = b1.Id, OverallScore = 88 };

            var b2 = new Business { Id = malformedPanId, OrganizationId = supOrg2.Id, Organization = supOrg2, LegalName = "Matrix ShortPan Supplier Beta", BusinessIdNumber = $"VP-S-{Guid.NewGuid():N}"[..16], Pan = "1234", VerificationStatus = VerificationStatus.VERIFIED };
            b2.TrustScore = new TrustScoreEntity { BusinessId = b2.Id, OverallScore = 82 };

            var b3 = new Business { Id = nullPanId, OrganizationId = supOrg3.Id, Organization = supOrg3, LegalName = "Matrix NullPan Supplier Gamma", BusinessIdNumber = $"VP-N-{Guid.NewGuid():N}"[..16], Pan = null, VerificationStatus = VerificationStatus.VERIFIED };
            b3.TrustScore = new TrustScoreEntity { BusinessId = b3.Id, OverallScore = 76 };

            var b4 = new Business { Id = ineligibleId, OrganizationId = supOrg4.Id, Organization = supOrg4, LegalName = "Matrix LowScore Supplier Delta", BusinessIdNumber = $"VP-L-{Guid.NewGuid():N}"[..16], Pan = "LOWSC1234L", VerificationStatus = VerificationStatus.IN_PROGRESS };
            b4.TrustScore = new TrustScoreEntity { BusinessId = b4.Id, OverallScore = 40 };

            var b5 = new Business { Id = buyerOwnedBizId, OrganizationId = buyerOrg.Id, Organization = buyerOrg, LegalName = "Matrix Private Buyer Business", BusinessIdNumber = $"VP-B-{Guid.NewGuid():N}"[..16], Pan = "BUYER9999B", VerificationStatus = VerificationStatus.VERIFIED };
            b5.TrustScore = new TrustScoreEntity { BusinessId = b5.Id, OverallScore = 95 };

            var b6 = new Business { Id = nullOrgBizId, OrganizationId = Guid.Empty, LegalName = "Matrix NullOrg Business", BusinessIdNumber = $"VP-O-{Guid.NewGuid():N}"[..16], Pan = "NULLO1111N", VerificationStatus = VerificationStatus.VERIFIED };
            b6.TrustScore = new TrustScoreEntity { BusinessId = b6.Id, OverallScore = 92 };

            db.Businesses.AddRange(b1, b2, b3, b4, b5, b6);
            db.TrustScores.AddRange(b1.TrustScore, b2.TrustScore, b3.TrustScore, b4.TrustScore, b5.TrustScore, b6.TrustScore);
            await db.SaveChangesAsync();
        }

        var buyer = await RegisterAndLoginAsync("BUYER", "BUYER");
        var verifier = await LoginAsync("verifier@veripass.in", Environment.GetEnvironmentVariable("VERIFIER_PASSWORD") ?? "Verifier@VeriPass2026!");
        var admin = await LoginAsync("admin@veripass.in", Environment.GetEnvironmentVariable("ADMIN_PASSWORD") ?? "Admin@VeriPass2026!");

        // BUYER tries ?buyerOnly=false bypass on /suppliers and /search
        foreach (var path in new[] { "/api/v1/suppliers?buyerOnly=false&pageSize=100", "/api/v1/suppliers/search?buyerOnly=false&pageSize=100" })
        {
            using var req = CreateAuthorizedRequest(HttpMethod.Get, path, buyer.AccessToken);
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            var items = await res.Content.ReadFromJsonAsync<List<SupplierSearchResultDto>>(_jsonOptions)
                ?? throw new InvalidOperationException("Expected non-null supplier list.");

            items.Select(x => x.BusinessId).Should().Contain(new[] { eligibleId, malformedPanId, nullPanId });
            items.Select(x => x.BusinessId).Should().NotContain(ineligibleId, "buyerOnly=false must not bypass eligibility");
            items.Select(x => x.BusinessId).Should().NotContain(buyerOwnedBizId, "BUYER businesses must be excluded");
            items.Select(x => x.BusinessId).Should().NotContain(nullOrgBizId, "null-organization businesses must be excluded for BUYER");

            var itemAlpha = items.First(x => x.BusinessId == eligibleId);
            itemAlpha.Pan.Should().Be("AA******3R");
            items.First(x => x.BusinessId == malformedPanId).Pan.Should().Be("****");
            items.First(x => x.BusinessId == nullPanId).Pan.Should().BeNull();
        }

        // Individual lookup for BUYER: eligible = 200 masked PAN; ineligible/buyerOwned/nullOrg = 404
        using (var reqEligible = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/suppliers/{eligibleId}", buyer.AccessToken))
        {
            var resEligible = await _client.SendAsync(reqEligible);
            resEligible.StatusCode.Should().Be(HttpStatusCode.OK);
            var dto = await resEligible.Content.ReadFromJsonAsync<SupplierSearchResultDto>(_jsonOptions);
            dto!.Pan.Should().Be("AA******3R");
        }

        foreach (var hiddenId in new[] { ineligibleId, buyerOwnedBizId, nullOrgBizId })
        {
            using var reqHidden = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/suppliers/{hiddenId}", buyer.AccessToken);
            var resHidden = await _client.SendAsync(reqHidden);
            resHidden.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        // Compare GET & POST for BUYER: filters out ineligible/buyerOwned/nullOrg and masks PAN
        var compareIds = new[] { eligibleId, ineligibleId, buyerOwnedBizId, nullOrgBizId };
        using (var getCompareReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/suppliers/compare?businessIds={string.Join(",", compareIds)}", buyer.AccessToken))
        {
            var res = await _client.SendAsync(getCompareReq);
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            var compared = await res.Content.ReadFromJsonAsync<List<SupplierCompareDto>>(_jsonOptions)
                ?? throw new InvalidOperationException("Expected non-null comparison results.");
            compared.Select(c => c.BusinessId).Should().BeEquivalentTo(new[] { eligibleId });
            compared[0].Pan.Should().Be("AA******3R");
        }

        using (var postCompareReq = CreateAuthorizedRequest(HttpMethod.Post, "/api/v1/suppliers/compare", buyer.AccessToken))
        {
            postCompareReq.Content = JsonContent.Create(compareIds);
            var res = await _client.SendAsync(postCompareReq);
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            var compared = await res.Content.ReadFromJsonAsync<List<SupplierCompareDto>>(_jsonOptions)
                ?? throw new InvalidOperationException("Expected non-null comparison results.");
            compared.Select(c => c.BusinessId).Should().BeEquivalentTo(new[] { eligibleId });
            compared[0].Pan.Should().Be("AA******3R");
        }

        // VERIFIER and ADMIN retain unmasked PAN and broader operational visibility (ineligible included, buyerOwned excluded)
        foreach (var privToken in new[] { verifier.AccessToken, admin.AccessToken })
        {
            using var reqPriv = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/suppliers/{eligibleId}", privToken);
            var resPriv = await _client.SendAsync(reqPriv);
            resPriv.StatusCode.Should().Be(HttpStatusCode.OK);
            var dtoPriv = await resPriv.Content.ReadFromJsonAsync<SupplierSearchResultDto>(_jsonOptions);
            dtoPriv!.Pan.Should().Be("AABCU9603R");

            using var reqIneligible = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/suppliers/{ineligibleId}", privToken);
            (await _client.SendAsync(reqIneligible)).StatusCode.Should().Be(HttpStatusCode.OK);

            using var reqBuyerBiz = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/suppliers/{buyerOwnedBizId}", privToken);
            (await _client.SendAsync(reqBuyerBiz)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task CrossTenantAccess_AndBuyerToBuyerIsolation_EnforceForbiddenAndOwnTenantAccess()
    {
        var supplierA = await RegisterAndLoginAsync("SUPPLIER", "SUPPLIER");
        var supplierB = await RegisterAndLoginAsync("SUPPLIER", "SUPPLIER");
        var buyerA = await RegisterAndLoginAsync("BUYER", "BUYER");
        var buyerB = await RegisterAndLoginAsync("BUYER", "BUYER");

        supplierA.OrganizationId.Should().NotBeNull();
        buyerA.OrganizationId.Should().NotBeNull();

        using var myBizReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/businesses/my-business", supplierA.AccessToken);
        var myBizRes = await _client.SendAsync(myBizReq);
        myBizRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var myBizDoc = JsonDocument.Parse(await myBizRes.Content.ReadAsStringAsync());
        var bizAId = myBizDoc.RootElement.GetProperty("id").GetGuid();

        using var ownBizReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/businesses/{bizAId}", supplierA.AccessToken);
        (await _client.SendAsync(ownBizReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var ownOrgReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/organizations/{supplierA.OrganizationId}", supplierA.AccessToken);
        (await _client.SendAsync(ownOrgReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Supplier B blocked from Supplier A resources
        foreach (var route in new[]
        {
            $"/api/v1/businesses/{bizAId}",
            $"/api/v1/organizations/{supplierA.OrganizationId}",
            $"/api/v1/businesses/{bizAId}/credentials",
            $"/api/v1/trust-score/{bizAId}",
            $"/api/v1/businesses/{bizAId}/risk"
        })
        {
            using var req = CreateAuthorizedRequest(HttpMethod.Get, route, supplierB.AccessToken);
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden, $"Supplier B must be forbidden from {route}");
        }

        // Seed Buyer A business + inactive passport + RiskSignal, plus Eligible Active Supplier vs Unpublished Supplier
        var buyerABizId = Guid.NewGuid();
        var buyerAPassportId = Guid.NewGuid();
        var eligibleSupBizId = Guid.NewGuid();
        var unpublishedSupBizId = Guid.NewGuid();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var buyerAOrg = await db.Organizations.FindAsync(buyerA.OrganizationId!.Value);
            buyerAOrg.Should().NotBeNull();

            var buyerABiz = new Business
            {
                Id = buyerABizId,
                OrganizationId = buyerAOrg!.Id,
                Organization = buyerAOrg,
                LegalName = "Buyer A Private Corp",
                BusinessIdNumber = $"VP-BA-{Guid.NewGuid():N}"[..16],
                VerificationStatus = VerificationStatus.IN_PROGRESS
            };
            buyerABiz.TrustScore = new TrustScoreEntity { BusinessId = buyerABizId, OverallScore = 88 };
            var buyerAPassport = new BusinessPassport
            {
                Id = buyerAPassportId,
                BusinessId = buyerABizId,
                Business = buyerABiz,
                PassportNumber = $"VP-PASS-BA-{Guid.NewGuid():N}"[..18],
                PublicIdentifier = $"ba-{Guid.NewGuid():N}",
                Status = "PENDING_VERIFICATION",
                VerificationScore = 88
            };

            var supOrgActive = new Organization { Id = Guid.NewGuid(), Name = "Active Eligible Sup", Type = OrganizationType.SUPPLIER, Email = $"act_{Guid.NewGuid():N}@v.in" };
            var supActiveBiz = new Business
            {
                Id = eligibleSupBizId,
                OrganizationId = supOrgActive.Id,
                Organization = supOrgActive,
                LegalName = "Active Eligible Supplier",
                BusinessIdNumber = $"VP-SA-{Guid.NewGuid():N}"[..16],
                VerificationStatus = VerificationStatus.VERIFIED
            };
            supActiveBiz.TrustScore = new TrustScoreEntity { BusinessId = eligibleSupBizId, OverallScore = 91 };
            var supActivePassport = new BusinessPassport
            {
                Id = Guid.NewGuid(),
                BusinessId = eligibleSupBizId,
                Business = supActiveBiz,
                PassportNumber = $"VP-PASS-SA-{Guid.NewGuid():N}"[..18],
                PublicIdentifier = $"sa-{Guid.NewGuid():N}",
                Status = "ACTIVE",
                VerificationScore = 91
            };

            var supOrgUnpub = new Organization { Id = Guid.NewGuid(), Name = "Unpublished Sup", Type = OrganizationType.SUPPLIER, Email = $"unp_{Guid.NewGuid():N}@v.in" };
            var supUnpubBiz = new Business
            {
                Id = unpublishedSupBizId,
                OrganizationId = supOrgUnpub.Id,
                Organization = supOrgUnpub,
                LegalName = "Unpublished Supplier",
                BusinessIdNumber = $"VP-SU-{Guid.NewGuid():N}"[..16],
                VerificationStatus = VerificationStatus.IN_PROGRESS
            };
            supUnpubBiz.TrustScore = new TrustScoreEntity { BusinessId = unpublishedSupBizId, OverallScore = 80 };
            var supUnpubPassport = new BusinessPassport
            {
                Id = Guid.NewGuid(),
                BusinessId = unpublishedSupBizId,
                Business = supUnpubBiz,
                PassportNumber = $"VP-PASS-SU-{Guid.NewGuid():N}"[..18],
                PublicIdentifier = $"su-{Guid.NewGuid():N}",
                Status = "UNPUBLISHED",
                VerificationScore = 80
            };

            db.Organizations.AddRange(supOrgActive, supOrgUnpub);
            db.Businesses.AddRange(buyerABiz, supActiveBiz, supUnpubBiz);
            db.TrustScores.AddRange(buyerABiz.TrustScore, supActiveBiz.TrustScore, supUnpubBiz.TrustScore);
            db.BusinessPassports.AddRange(buyerAPassport, supActivePassport, supUnpubPassport);
            await db.SaveChangesAsync();
        }

        // Buyer B MUST receive 403 Forbidden on Buyer A's business, risk, trust score, and inactive passport
        foreach (var route in new[]
        {
            $"/api/v1/businesses/{buyerABizId}",
            $"/api/v1/businesses/{buyerABizId}/risk",
            $"/api/v1/businesses/{buyerABizId}/trust-score",
            $"/api/v1/trust-score/{buyerABizId}",
            $"/api/v1/passports/{buyerAPassportId}",
            $"/api/v1/passports/{unpublishedSupBizId}"
        })
        {
            using var req = CreateAuthorizedRequest(HttpMethod.Get, route, buyerB.AccessToken);
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden, $"Buyer B must be denied IDOR access to {route}");
        }

        // Buyer A CAN access its own business & passport
        using (var ownBuyerBizReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/businesses/{buyerABizId}", buyerA.AccessToken))
            (await _client.SendAsync(ownBuyerBizReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        using (var ownBuyerPassReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/passports/{buyerAPassportId}", buyerA.AccessToken))
            (await _client.SendAsync(ownBuyerPassReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Buyer B CAN access eligible active published supplier business & passport
        using (var pubSupBizReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/businesses/{eligibleSupBizId}", buyerB.AccessToken))
            (await _client.SendAsync(pubSupBizReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        using (var pubSupPassReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/passports/{eligibleSupBizId}", buyerB.AccessToken))
            (await _client.SendAsync(pubSupPassReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Buyer Shortlist cross-tenant IDOR check
        using var createShortlistReq = CreateAuthorizedRequest(HttpMethod.Post, "/api/v1/shortlists", buyerA.AccessToken);
        createShortlistReq.Content = JsonContent.Create(new { name = "Buyer A Shortlist", description = "Confidential" });
        var createShortlistRes = await _client.SendAsync(createShortlistReq);
        createShortlistRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var shortlistDoc = JsonDocument.Parse(await createShortlistRes.Content.ReadAsStringAsync());
        var shortlistId = shortlistDoc.RootElement.GetProperty("shortlistId").GetGuid();

        using (var foreignShortlistReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/shortlists/{shortlistId}", buyerB.AccessToken))
            (await _client.SendAsync(foreignShortlistReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using (var foreignOrgQueryReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/shortlists?organizationId={buyerA.OrganizationId}", buyerB.AccessToken))
            (await _client.SendAsync(foreignOrgQueryReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task RoleClaims_WithShortRoleClaimUriClaimOrBoth_WorkConsistently()
    {
        // 1. Unit check on CurrentUserService & PermissionHandler with ClaimTypes.Role, literal "role", and duplicates/whitespace
        var accessor = new HttpContextAccessor();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Role, " BUYER "),
                new Claim("role", "buyer"),
                new Claim("role", "   "),
                new Claim("role", "VERIFIER")
            }, "TestAuth"))
        };

        var currentUser = new CurrentUserService(accessor);
        currentUser.Roles.Should().HaveCount(2);
        currentUser.Roles.Should().Contain(r => string.Equals(r, "BUYER", StringComparison.OrdinalIgnoreCase));
        currentUser.Roles.Should().Contain(r => string.Equals(r, "VERIFIER", StringComparison.OrdinalIgnoreCase));

        var permHandler = new PermissionHandler();
        var adminPrincipal = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("role", "ADMIN") }, "TestAuth"));
        var authCtx = new AuthorizationHandlerContext(new[] { new PermissionRequirement("audit:read") }, adminPrincipal, null);
        await permHandler.HandleAsync(authCtx);
        authCtx.HasSucceeded.Should().BeTrue("literal 'role' ADMIN claim must satisfy PermissionHandler");

        // 2. End-to-end HTTP JWT with literal "role" claim
        var shortRoleBuyerToken = BuildCustomJwt("role", "BUYER", orgId: Guid.NewGuid());
        using (var req = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/suppliers", shortRoleBuyerToken))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.OK);

        var shortRoleSupplierToken = BuildCustomJwt("role", "SUPPLIER", orgId: Guid.NewGuid());
        using (var req = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/suppliers", shortRoleSupplierToken))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var uriRoleVerifierToken = BuildCustomJwt(ClaimTypes.Role, "VERIFIER", orgId: Guid.NewGuid());
        using (var req = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/suppliers", uriRoleVerifierToken))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DocumentsDownload_EnforcesSignedUrlOrOwnership_AndRejectsMissingFilesWithNotFound()
    {
        var signedUrlService = _factory.Services.GetRequiredService<ISignedUrlService>();
        const string missingKey = "missing-document-9999.pdf";

        var unsignedRes = await _client.GetAsync($"/api/v1/documents/download/{missingKey}");
        unsignedRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var badSigRes = await _client.GetAsync($"/api/v1/documents/download/{missingKey}?expires={DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds()}&sig=invalid");
        badSigRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var buyer = await RegisterAndLoginAsync("BUYER", "BUYER");
        using var buyerUnsignedReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/documents/download/{missingKey}", buyer.AccessToken);
        var buyerUnsignedRes = await _client.SendAsync(buyerUnsignedReq);
        buyerUnsignedRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var signedUrl = signedUrlService.GenerateSignedUrl(missingKey, TimeSpan.FromMinutes(10));
        var signedRes = await _client.GetAsync(signedUrl);
        signedRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task PublicPassportEndpoints_RemainAnonymouslyAccessible()
    {
        var qrRes = await _client.GetAsync("/api/v1/public/passports/sample-id/qr");
        qrRes.StatusCode.Should().Be(HttpStatusCode.OK);
        qrRes.Content.Headers.ContentType?.MediaType.Should().Be("image/svg+xml");

        var verifyRes = await _client.GetAsync("/api/v1/public/passports/nonexistent-identifier/verify");
        verifyRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task BuyerOnboardingSearch_MasksPanConsistently_AndBlocksSupplierRole()
    {
        var eligibleBizId = Guid.NewGuid();
        var shortPanBizId = Guid.NewGuid();
        const string fullValidPan = "ONBVA9603R";

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var org1 = new Organization { Id = Guid.NewGuid(), Name = "Onb Masked Sup", Type = OrganizationType.SUPPLIER, Email = $"onb1_{Guid.NewGuid():N}@v.in" };
            var org2 = new Organization { Id = Guid.NewGuid(), Name = "Onb ShortPan Sup", Type = OrganizationType.SUPPLIER, Email = $"onb2_{Guid.NewGuid():N}@v.in" };
            db.Organizations.AddRange(org1, org2);

            var b1 = new Business { Id = eligibleBizId, OrganizationId = org1.Id, Organization = org1, LegalName = "Onboarding Masking Unique Alpha", BusinessIdNumber = $"VP-OM-{Guid.NewGuid():N}"[..16], Pan = fullValidPan, Gstin = "27ONBVA9603R1ZM", VerificationStatus = VerificationStatus.VERIFIED };
            b1.TrustScore = new TrustScoreEntity { BusinessId = b1.Id, OverallScore = 88 };

            var b2 = new Business { Id = shortPanBizId, OrganizationId = org2.Id, Organization = org2, LegalName = "Onboarding Masking Unique Beta", BusinessIdNumber = $"VP-OS-{Guid.NewGuid():N}"[..16], Pan = "123", VerificationStatus = VerificationStatus.VERIFIED };
            b2.TrustScore = new TrustScoreEntity { BusinessId = b2.Id, OverallScore = 85 };

            db.Businesses.AddRange(b1, b2);
            db.TrustScores.AddRange(b1.TrustScore, b2.TrustScore);
            await db.SaveChangesAsync();
        }

        var supplier = await RegisterAndLoginAsync("SUPPLIER", "SUPPLIER");
        using (var supReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/buyer/onboarding/suppliers/search?q=Onboarding%20Masking%20Unique", supplier.AccessToken))
        {
            (await _client.SendAsync(supReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        var buyer = await RegisterAndLoginAsync("BUYER", "BUYER");
        using var buyerReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/buyer/onboarding/suppliers/search?q=Onboarding%20Masking%20Unique", buyer.AccessToken);
        var buyerRes = await _client.SendAsync(buyerReq);
        buyerRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var rawBody = await buyerRes.Content.ReadAsStringAsync();
        rawBody.Should().NotContain(fullValidPan, "buyer onboarding search response must never expose raw PAN");
        rawBody.Should().Contain("ON******3R");
        rawBody.Should().Contain("***");
    }
}
