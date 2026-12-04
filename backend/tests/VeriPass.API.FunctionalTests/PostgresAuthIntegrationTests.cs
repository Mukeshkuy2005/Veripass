using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using VeriPass.Application.Auth;
using VeriPass.Application.Common.Interfaces;
using VeriPass.Application.Suppliers;
using VeriPass.Domain.Entities;
using VeriPass.Domain.Enums;
using VeriPass.Infrastructure.Identity;
using VeriPass.Infrastructure.Persistence;
using Xunit;
using TrustScoreEntity = VeriPass.Domain.Entities.TrustScore;

namespace VeriPass.API.FunctionalTests;

public class PostgresWebApplicationFactory : WebApplicationFactory<Program>
{
    public static string RequireConnectionString()
    {
        var cs = Environment.GetEnvironmentVariable("VERIPASS_POSTGRES_CONNECTION")
            ?? Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");

        if (string.IsNullOrWhiteSpace(cs))
        {
            throw new InvalidOperationException(
                "VERIPASS_POSTGRES_CONNECTION environment variable is required to run PostgreSQL integration tests. " +
                "Do not fall back to InMemoryDatabase.");
        }

        return cs;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("UseInMemoryDatabase", "false");
        builder.UseSetting("ConnectionStrings:DefaultConnection", RequireConnectionString());
    }
}

[Trait("Category", "PostgresIntegration")]
public class PostgresAuthIntegrationTests : IClassFixture<PostgresWebApplicationFactory>
{
    private readonly PostgresWebApplicationFactory _factory;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public PostgresAuthIntegrationTests(PostgresWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static async Task EnsurePostgresReachableAsync()
    {
        var cs = PostgresWebApplicationFactory.RequireConnectionString();
        await using var conn = new NpgsqlConnection(cs);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT 1;", conn);
        var scalar = await cmd.ExecuteScalarAsync();
        Convert.ToInt32(scalar).Should().Be(1);
    }

    private static async Task<AuthResponseDto> RegisterAndLoginAsync(HttpClient client, string role, string orgType, JsonSerializerOptions opts)
    {
        var email = $"pg_{role.ToLowerInvariant()}_{Guid.NewGuid():N}@veripass.in";
        var password = "PgSecureUser123!";
        var regRes = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            password,
            firstName = "Postgres",
            lastName = role,
            organizationName = $"PG {role} Org {Guid.NewGuid():N}",
            organizationType = orgType,
            role
        });
        regRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var loginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        loginRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = await loginRes.Content.ReadFromJsonAsync<AuthResponseDto>(opts);
        auth.Should().NotBeNull();
        return auth!;
    }

    [Fact]
    public async Task PostgresBootstrapUsers_AndJwtProtectedEndpoints_WorkEndToEnd()
    {
        await EnsurePostgresReachableAsync();

        var client = _factory.CreateClient();

        // Confirm DI wired real Npgsql PostgreSQL provider (not InMemory)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Database.ProviderName.Should().Contain("Npgsql");
        }

        // 1. Bootstrap Admin login
        var adminLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@veripass.in",
            password = Environment.GetEnvironmentVariable("ADMIN_PASSWORD") ?? "Admin@VeriPass2026!"
        });
        adminLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminAuth = await adminLogin.Content.ReadFromJsonAsync<AuthResponseDto>(_jsonOptions);
        adminAuth.Should().NotBeNull();
        adminAuth!.AccessToken.Should().NotBeNullOrWhiteSpace();
        adminAuth.OrganizationId.Should().NotBeNull();

        var adminJwt = new JwtSecurityTokenHandler().ReadJwtToken(adminAuth.AccessToken);
        adminJwt.Claims.Where(c => c.Type == ClaimTypes.Role || c.Type == "role")
            .Select(c => c.Value)
            .Should().Contain(r => string.Equals(r, "ADMIN", StringComparison.OrdinalIgnoreCase));

        // 2. Bootstrap Verifier login + protected verifier profile
        var verifierLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "verifier@veripass.in",
            password = Environment.GetEnvironmentVariable("VERIFIER_PASSWORD") ?? "Verifier@VeriPass2026!"
        });
        verifierLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var verifierAuth = await verifierLogin.Content.ReadFromJsonAsync<AuthResponseDto>(_jsonOptions);
        verifierAuth.Should().NotBeNull();
        verifierAuth!.AccessToken.Should().NotBeNullOrWhiteSpace();

        using var profileReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/verifier/profile");
        profileReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", verifierAuth.AccessToken);
        var profileRes = await client.SendAsync(profileReq);
        profileRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Register new user in PostgreSQL, log in, call protected notifications, and refresh token
        var userAuth = await RegisterAndLoginAsync(client, "SUPPLIER", "SUPPLIER", _jsonOptions);

        var anonNotifRes = await client.GetAsync("/api/v1/notifications");
        anonNotifRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var authNotifReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/notifications");
        authNotifReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userAuth.AccessToken);
        var authNotifRes = await client.SendAsync(authNotifReq);
        authNotifRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var refreshRes = await client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            refreshToken = userAuth.RefreshToken
        });
        refreshRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshedAuth = await refreshRes.Content.ReadFromJsonAsync<AuthResponseDto>(_jsonOptions);
        refreshedAuth.Should().NotBeNull();
        refreshedAuth!.AccessToken.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task PostgresAuthorizationQueries_EnforceTenantIsolation_SupplierPolicy_Documents_Verifications_AndNotifications()
    {
        await EnsurePostgresReachableAsync();

        var client = _factory.CreateClient();
        var supplierA = await RegisterAndLoginAsync(client, "SUPPLIER", "SUPPLIER", _jsonOptions);
        var supplierB = await RegisterAndLoginAsync(client, "SUPPLIER", "SUPPLIER", _jsonOptions);
        var buyerA = await RegisterAndLoginAsync(client, "BUYER", "BUYER", _jsonOptions);
        var buyerB = await RegisterAndLoginAsync(client, "BUYER", "BUYER", _jsonOptions);

        var verifierLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "verifier@veripass.in",
            password = Environment.GetEnvironmentVariable("VERIFIER_PASSWORD") ?? "Verifier@VeriPass2026!"
        });
        verifierLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var verifier = await verifierLogin.Content.ReadFromJsonAsync<AuthResponseDto>(_jsonOptions);

        var supABizId = Guid.NewGuid();
        var supADocId = Guid.NewGuid();
        var buyerABizId = Guid.NewGuid();
        var buyerAPassportId = Guid.NewGuid();
        var ineligibleSupBizId = Guid.NewGuid();
        var notifAId = Guid.NewGuid();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var supAOrg = await db.Organizations.FindAsync(supplierA.OrganizationId!.Value);
            var buyerAOrg = await db.Organizations.FindAsync(buyerA.OrganizationId!.Value);

            var supABiz = new Business
            {
                Id = supABizId,
                OrganizationId = supAOrg!.Id,
                Organization = supAOrg,
                LegalName = "PG Eligible Supplier A",
                BusinessIdNumber = $"PG-SA-{Guid.NewGuid():N}"[..16],
                Pan = "PGPAN1234A",
                VerificationStatus = VerificationStatus.VERIFIED
            };
            supABiz.TrustScore = new TrustScoreEntity { BusinessId = supABizId, OverallScore = 88 };
            var supAPassport = new BusinessPassport
            {
                Id = Guid.NewGuid(),
                BusinessId = supABizId,
                Business = supABiz,
                PassportNumber = $"PG-P-{Guid.NewGuid():N}"[..16],
                PublicIdentifier = $"pg-sa-{Guid.NewGuid():N}",
                Status = "ACTIVE",
                VerificationScore = 88
            };
            var docA = new Document
            {
                Id = supADocId,
                BusinessId = supABizId,
                Business = supABiz,
                DocumentType = "GST_CERT",
                OriginalFileName = "gst.pdf",
                StorageKey = $"pg-doc-{Guid.NewGuid():N}.pdf",
                MimeType = "application/pdf",
                Sha256Hash = new string('a', 64),
                FileSize = 1024
            };

            var buyerABiz = new Business
            {
                Id = buyerABizId,
                OrganizationId = buyerAOrg!.Id,
                Organization = buyerAOrg,
                LegalName = "PG Private Buyer A Business",
                BusinessIdNumber = $"PG-BA-{Guid.NewGuid():N}"[..16],
                Pan = "PGBUY1234B",
                VerificationStatus = VerificationStatus.VERIFIED
            };
            buyerABiz.TrustScore = new TrustScoreEntity { BusinessId = buyerABizId, OverallScore = 92 };
            var buyerAPassport = new BusinessPassport
            {
                Id = buyerAPassportId,
                BusinessId = buyerABizId,
                Business = buyerABiz,
                PassportNumber = $"PG-BP-{Guid.NewGuid():N}"[..16],
                PublicIdentifier = $"pg-ba-{Guid.NewGuid():N}",
                Status = "UNPUBLISHED",
                VerificationScore = 92
            };

            var inelOrg = new Organization { Id = Guid.NewGuid(), Name = "PG Ineligible Sup Org", Type = OrganizationType.SUPPLIER, Email = $"pg_in_{Guid.NewGuid():N}@v.in" };
            var inelBiz = new Business
            {
                Id = ineligibleSupBizId,
                OrganizationId = inelOrg.Id,
                Organization = inelOrg,
                LegalName = "PG Ineligible Low Score Sup",
                BusinessIdNumber = $"PG-IN-{Guid.NewGuid():N}"[..16],
                Pan = "PGINE9999I",
                VerificationStatus = VerificationStatus.IN_PROGRESS
            };
            inelBiz.TrustScore = new TrustScoreEntity { BusinessId = ineligibleSupBizId, OverallScore = 40 };

            var notifA = new Notification
            {
                Id = notifAId,
                UserId = supplierA.UserId,
                Type = NotificationType.SYSTEM,
                Title = "PG Auth Test",
                Message = "Private notification"
            };

            db.Organizations.Add(inelOrg);
            db.Businesses.AddRange(supABiz, buyerABiz, inelBiz);
            db.TrustScores.AddRange(supABiz.TrustScore, buyerABiz.TrustScore, inelBiz.TrustScore);
            db.BusinessPassports.AddRange(supAPassport, buyerAPassport);
            db.Documents.Add(docA);
            db.Notifications.Add(notifA);
            await db.SaveChangesAsync();

            // Direct EF Core PostgreSQL translation test of ResourceAuthorizationService
            var httpAccessor = new HttpContextAccessor
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, buyerB.UserId.ToString()),
                        new Claim("org_id", buyerB.OrganizationId!.Value.ToString()),
                        new Claim("role", "BUYER")
                    }, "Test"))
                }
            };
            var authzService = new ResourceAuthorizationService(db, new CurrentUserService(httpAccessor));
            (await authzService.CanAccessBusinessAsync(supABizId, allowBuyerRead: true)).Should().BeTrue("eligible supplier readable by buyer under Npgsql");
            (await authzService.CanAccessBusinessAsync(buyerABizId, allowBuyerRead: true)).Should().BeFalse("foreign buyer business denied under Npgsql");
            (await authzService.CanAccessBusinessAsync(ineligibleSupBizId, allowBuyerRead: true)).Should().BeFalse("ineligible supplier denied under Npgsql");
            (await authzService.CanAccessPassportAsync(supABizId, requireOwnerOrAdmin: false)).Should().BeTrue("active eligible supplier passport readable under Npgsql");
            (await authzService.CanAccessPassportAsync(buyerAPassportId, requireOwnerOrAdmin: false)).Should().BeFalse("foreign unpublished buyer passport denied under Npgsql");
            (await authzService.CanAccessDocumentAsync(supADocId)).Should().BeFalse("foreign document denied under Npgsql");
        }

        // SuppliersController: SUPPLIER = 403, BUYER = 200 masked PAN + filtered, VERIFIER = 200 full PAN
        using (var reqSup = new HttpRequestMessage(HttpMethod.Get, "/api/v1/suppliers"))
        {
            reqSup.Headers.Authorization = new AuthenticationHeaderValue("Bearer", supplierA.AccessToken);
            (await client.SendAsync(reqSup)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        using (var reqBuyer = new HttpRequestMessage(HttpMethod.Get, "/api/v1/suppliers?buyerOnly=false&pageSize=100"))
        {
            reqBuyer.Headers.Authorization = new AuthenticationHeaderValue("Bearer", buyerB.AccessToken);
            var resBuyer = await client.SendAsync(reqBuyer);
            resBuyer.StatusCode.Should().Be(HttpStatusCode.OK);
            var list = await resBuyer.Content.ReadFromJsonAsync<List<SupplierSearchResultDto>>(_jsonOptions)
                ?? throw new InvalidOperationException("Expected non-null supplier search results.");
            list.Select(x => x.BusinessId).Should().Contain(supABizId);
            list.Select(x => x.BusinessId).Should().NotContain(ineligibleSupBizId);
            list.Select(x => x.BusinessId).Should().NotContain(buyerABizId);
            list.First(x => x.BusinessId == supABizId).Pan.Should().Be("PG******4A");
        }

        using (var reqVerifierSup = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/suppliers/{supABizId}"))
        {
            reqVerifierSup.Headers.Authorization = new AuthenticationHeaderValue("Bearer", verifier!.AccessToken);
            var resVer = await client.SendAsync(reqVerifierSup);
            resVer.StatusCode.Should().Be(HttpStatusCode.OK);
            var dtoVer = await resVer.Content.ReadFromJsonAsync<SupplierSearchResultDto>(_jsonOptions)
                ?? throw new InvalidOperationException("Expected non-null supplier DTO.");
            dtoVer.Pan.Should().Be("PGPAN1234A");
        }

        // DocumentsController: cross-tenant 403 vs owner 200
        using (var reqForeignDoc = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/documents/{supADocId}"))
        {
            reqForeignDoc.Headers.Authorization = new AuthenticationHeaderValue("Bearer", supplierB.AccessToken);
            (await client.SendAsync(reqForeignDoc)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        using (var reqOwnDoc = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/documents/{supADocId}"))
        {
            reqOwnDoc.Headers.Authorization = new AuthenticationHeaderValue("Bearer", supplierA.AccessToken);
            (await client.SendAsync(reqOwnDoc)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // VerificationsController: SUPPLIER 403 on queue & foreign business, VERIFIER 200 on queue
        using (var reqQueueSup = new HttpRequestMessage(HttpMethod.Get, "/api/v1/verifier/queue"))
        {
            reqQueueSup.Headers.Authorization = new AuthenticationHeaderValue("Bearer", supplierA.AccessToken);
            (await client.SendAsync(reqQueueSup)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        using (var reqQueueVer = new HttpRequestMessage(HttpMethod.Get, "/api/v1/verifier/queue"))
        {
            reqQueueVer.Headers.Authorization = new AuthenticationHeaderValue("Bearer", verifier!.AccessToken);
            (await client.SendAsync(reqQueueVer)).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        using (var reqForeignBizVer = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/businesses/{supABizId}/verification"))
        {
            reqForeignBizVer.Headers.Authorization = new AuthenticationHeaderValue("Bearer", supplierB.AccessToken);
            (await client.SendAsync(reqForeignBizVer)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // NotificationsController.MarkRead: foreign user 403, owner 200
        using (var reqForeignNotif = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/notifications/{notifAId}/read"))
        {
            reqForeignNotif.Headers.Authorization = new AuthenticationHeaderValue("Bearer", supplierB.AccessToken);
            (await client.SendAsync(reqForeignNotif)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        using (var reqOwnNotif = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/notifications/{notifAId}/read"))
        {
            reqOwnNotif.Headers.Authorization = new AuthenticationHeaderValue("Bearer", supplierA.AccessToken);
            (await client.SendAsync(reqOwnNotif)).StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }
}
