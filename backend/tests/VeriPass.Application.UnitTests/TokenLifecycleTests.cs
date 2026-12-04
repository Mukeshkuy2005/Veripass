using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Moq;
using VeriPass.Application.Auth;
using VeriPass.Application.Common.Interfaces;
using VeriPass.Domain.Entities;
using VeriPass.Domain.Enums;
using VeriPass.Infrastructure.Identity;
using VeriPass.Infrastructure.Persistence;

namespace VeriPass.Application.UnitTests;

public class TokenLifecycleTests
{
    private const string TestSecret = "VERIPASS_UNIT_TEST_JWT_SECRET_KEY_AT_LEAST_32_CHARS_LONG_2026!";

    private static IConfiguration BuildJwtConfig(int expiryMinutes = 15, int refreshDays = 7, string? secret = TestSecret)
    {
        var dict = new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = "VeriPass",
            ["Jwt:Audience"] = "VeriPassClients",
            ["Jwt:ExpiryMinutes"] = expiryMinutes.ToString(),
            ["Jwt:RefreshTokenExpiryDays"] = refreshDays.ToString()
        };

        if (secret != null)
        {
            dict["Jwt:Secret"] = secret;
        }

        return new ConfigurationBuilder()
            .AddInMemoryCollection(dict)
            .Build();
    }

    private static ApplicationDbContext CreateDbContext(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(dbName ?? Guid.NewGuid().ToString())
            .Options;

        return new ApplicationDbContext(options);
    }

    private static async Task<(User User, Organization Org, Role Role)> SeedActiveUserAsync(ApplicationDbContext context, string email = "vendor@veripass.in")
    {
        var role = new Role { Id = Guid.NewGuid(), Name = "SUPPLIER", Description = "Supplier Role" };
        var org = new Organization { Id = Guid.NewGuid(), Name = "Acme Exports Pvt Ltd", Type = OrganizationType.SUPPLIER, IsActive = true };
        var perm = new Permission { Id = Guid.NewGuid(), Code = "PASSPORT_READ", Module = "PASSPORT", Description = "Read passport" };
        var rolePerm = new RolePermission { RoleId = role.Id, PermissionId = perm.Id, Role = role, Permission = perm };
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            PasswordHash = "hashed_Password@123",
            FirstName = "Asha",
            LastName = "Nair",
            Status = "ACTIVE",
            EmailVerified = true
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
        context.Permissions.Add(perm);
        context.RolePermissions.Add(rolePerm);
        context.Organizations.Add(org);
        context.Users.Add(user);
        await context.SaveChangesAsync();

        return (user, org, role);
    }

    [Fact]
    public async Task JwtTokenService_GenerateAccessToken_ShouldContainValidClaimsAndConfiguredExpiry()
    {
        using var context = CreateDbContext();
        var (user, org, role) = await SeedActiveUserAsync(context);
        var tokenService = new JwtTokenService(BuildJwtConfig(expiryMinutes: 15));

        var jwt = tokenService.GenerateAccessToken(user, org, role, new[] { "PASSPORT_READ" });

        var handler = new JwtSecurityTokenHandler();
        var validationParams = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = "VeriPass",
            ValidAudience = "VeriPassClients",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestSecret))
        };

        var principal = handler.ValidateToken(jwt, validationParams, out var validatedToken);
        var jwtToken = (JwtSecurityToken)validatedToken;

        principal.FindFirstValue(ClaimTypes.NameIdentifier).Should().Be(user.Id.ToString());
        principal.FindFirstValue(ClaimTypes.Email).Should().Be(user.Email);
        principal.FindFirstValue("org_id").Should().Be(org.Id.ToString());
        principal.FindFirstValue(ClaimTypes.Role).Should().Be("SUPPLIER");
        principal.FindAll("permission").Select(c => c.Value).Should().Contain("PASSPORT_READ");
        jwtToken.Claims.Select(c => c.Type).Should().NotContain(t => t.Contains("password", StringComparison.OrdinalIgnoreCase));

        var remaining = jwtToken.ValidTo - DateTime.UtcNow;
        remaining.Should().BeCloseTo(TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(1));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short-secret-under-32-bytes")]
    public void JwtTokenService_GenerateAccessToken_ShouldThrow_WhenSecretMissingOrWeak(string? secret)
    {
        var tokenService = new JwtTokenService(BuildJwtConfig(secret: secret));
        var user = new User { Id = Guid.NewGuid(), Email = "a@b.com", FirstName = "A", LastName = "B" };

        var act = () => tokenService.GenerateAccessToken(user, null, null, Array.Empty<string>());

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void JwtTokenService_GenerateRefreshTokenAndHashToken_ShouldBeOpaqueAndSha256Hex()
    {
        var tokenService = new JwtTokenService(BuildJwtConfig());

        var token1 = tokenService.GenerateRefreshToken();
        var token2 = tokenService.GenerateRefreshToken();

        token1.Should().NotBeNullOrWhiteSpace();
        token1.Should().NotBe(token2);

        var hash1 = tokenService.HashToken(token1);
        var hash2 = tokenService.HashToken(token1);

        hash1.Should().Be(hash2);
        hash1.Length.Should().Be(64);
        hash1.Should().NotBe(token1);
    }

    [Fact]
    public async Task RefreshTokenHandler_ShouldRotateToken_SetReplacedByToken_AndRecordIp()
    {
        using var context = CreateDbContext();
        var (user, _, _) = await SeedActiveUserAsync(context);
        var tokenService = new JwtTokenService(BuildJwtConfig());

        var rawToken = tokenService.GenerateRefreshToken();
        var initialHash = tokenService.HashToken(rawToken);
        context.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = initialHash,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            CreatedByIp = "192.168.1.10"
        });
        await context.SaveChangesAsync();

        var currentUserMock = new Mock<ICurrentUserService>();
        currentUserMock.Setup(c => c.ClientIpAddress).Returns("10.10.20.30");

        var handler = new RefreshTokenCommandHandler(context, tokenService, currentUserMock.Object);
        var result = await handler.Handle(new RefreshTokenCommand(rawToken), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.AccessToken.Should().NotBeNullOrWhiteSpace();
        result.Value.RefreshToken.Should().NotBeNullOrWhiteSpace().And.NotBe(rawToken);

        var oldEntity = await context.RefreshTokens.FirstAsync(t => t.TokenHash == initialHash);
        oldEntity.IsRevoked.Should().BeTrue();
        oldEntity.RevokedAt.Should().NotBeNull();
        oldEntity.ReplacedByToken.Should().Be(tokenService.HashToken(result.Value.RefreshToken));

        var newEntity = await context.RefreshTokens.FirstAsync(t => t.TokenHash == oldEntity.ReplacedByToken);
        newEntity.IsRevoked.Should().BeFalse();
        newEntity.CreatedByIp.Should().Be("10.10.20.30");
        newEntity.ExpiresAt.Should().BeAfter(DateTime.UtcNow.AddDays(6));
    }

    [Fact]
    public async Task RefreshTokenHandler_WhenRevokedTokenIsReused_ShouldRevokeAllUserTokensAndLogSecurityAudit()
    {
        using var context = CreateDbContext();
        var (user, _, _) = await SeedActiveUserAsync(context);
        var tokenService = new JwtTokenService(BuildJwtConfig());

        var compromisedRaw = tokenService.GenerateRefreshToken();
        var compromisedHash = tokenService.HashToken(compromisedRaw);
        var activeSiblingHash = tokenService.HashToken(tokenService.GenerateRefreshToken());

        context.RefreshTokens.AddRange(
            new RefreshToken
            {
                UserId = user.Id,
                TokenHash = compromisedHash,
                ExpiresAt = DateTime.UtcNow.AddDays(7),
                IsRevoked = true,
                RevokedAt = DateTime.UtcNow.AddMinutes(-5)
            },
            new RefreshToken
            {
                UserId = user.Id,
                TokenHash = activeSiblingHash,
                ExpiresAt = DateTime.UtcNow.AddDays(7),
                IsRevoked = false
            });
        await context.SaveChangesAsync();

        var handler = new RefreshTokenCommandHandler(context, tokenService);
        var result = await handler.Handle(new RefreshTokenCommand(compromisedRaw), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("already been used or revoked");

        var activeSibling = await context.RefreshTokens.FirstAsync(t => t.TokenHash == activeSiblingHash);
        activeSibling.IsRevoked.Should().BeTrue();
        activeSibling.RevokedAt.Should().NotBeNull();

        var audit = await context.AuditLogs.FirstOrDefaultAsync(a => a.UserId == user.Id && a.Action == "REFRESH_TOKEN_REUSE_DETECTED");
        audit.Should().NotBeNull();
        audit!.Result.Should().Be("DENIED");
    }

    [Fact]
    public async Task RefreshTokenHandler_WhenExpiredOrSuspended_ShouldReject()
    {
        using var context = CreateDbContext();
        var (user, _, _) = await SeedActiveUserAsync(context);
        var tokenService = new JwtTokenService(BuildJwtConfig());

        var expiredRaw = tokenService.GenerateRefreshToken();
        context.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = tokenService.HashToken(expiredRaw),
            ExpiresAt = DateTime.UtcNow.AddMinutes(-1)
        });
        await context.SaveChangesAsync();

        var handler = new RefreshTokenCommandHandler(context, tokenService);
        var expiredResult = await handler.Handle(new RefreshTokenCommand(expiredRaw), CancellationToken.None);
        expiredResult.IsSuccess.Should().BeFalse();

        var activeRaw = tokenService.GenerateRefreshToken();
        context.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = tokenService.HashToken(activeRaw),
            ExpiresAt = DateTime.UtcNow.AddDays(7)
        });
        user.Status = "SUSPENDED";
        await context.SaveChangesAsync();

        var suspendedResult = await handler.Handle(new RefreshTokenCommand(activeRaw), CancellationToken.None);
        suspendedResult.IsSuccess.Should().BeFalse();
        suspendedResult.Error.Should().Contain("suspended");
    }

    [Fact]
    public async Task RefreshTokenHandler_ConcurrentRefreshWithSameToken_ShouldAllowOnlyOneSuccess()
    {
        var dbName = Guid.NewGuid().ToString();
        var tokenService = new JwtTokenService(BuildJwtConfig());
        var rawToken = tokenService.GenerateRefreshToken();

        using (var seedContext = CreateDbContext(dbName))
        {
            var (user, _, _) = await SeedActiveUserAsync(seedContext);
            seedContext.RefreshTokens.Add(new RefreshToken
            {
                UserId = user.Id,
                TokenHash = tokenService.HashToken(rawToken),
                ExpiresAt = DateTime.UtcNow.AddDays(7)
            });
            await seedContext.SaveChangesAsync();
        }

        using var ctx1 = CreateDbContext(dbName);
        using var ctx2 = CreateDbContext(dbName);
        var handler1 = new RefreshTokenCommandHandler(ctx1, tokenService);
        var handler2 = new RefreshTokenCommandHandler(ctx2, tokenService);

        var results = await Task.WhenAll(
            handler1.Handle(new RefreshTokenCommand(rawToken), CancellationToken.None),
            handler2.Handle(new RefreshTokenCommand(rawToken), CancellationToken.None));

        results.Count(r => r.IsSuccess).Should().Be(1);
        results.Count(r => !r.IsSuccess).Should().Be(1);
    }

    [Fact]
    public async Task LogoutHandler_ShouldRevokeOwnedToken_IgnoreForeignToken_AndRevokeAllWhenOmitted()
    {
        using var context = CreateDbContext();
        var (user1, _, _) = await SeedActiveUserAsync(context, "u1@veripass.in");
        var user2 = new User { Id = Guid.NewGuid(), Email = "u2@veripass.in", PasswordHash = "h", FirstName = "U", LastName = "2", Status = "ACTIVE" };
        context.Users.Add(user2);

        var tokenService = new JwtTokenService(BuildJwtConfig());
        var u1RawA = tokenService.GenerateRefreshToken();
        var u1RawB = tokenService.GenerateRefreshToken();
        var u2Raw = tokenService.GenerateRefreshToken();

        context.RefreshTokens.AddRange(
            new RefreshToken { UserId = user1.Id, TokenHash = tokenService.HashToken(u1RawA), ExpiresAt = DateTime.UtcNow.AddDays(7) },
            new RefreshToken { UserId = user1.Id, TokenHash = tokenService.HashToken(u1RawB), ExpiresAt = DateTime.UtcNow.AddDays(7) },
            new RefreshToken { UserId = user2.Id, TokenHash = tokenService.HashToken(u2Raw), ExpiresAt = DateTime.UtcNow.AddDays(7) });
        await context.SaveChangesAsync();

        var currentUserMock = new Mock<ICurrentUserService>();
        currentUserMock.Setup(c => c.UserId).Returns(user1.Id);

        var handler = new LogoutCommandHandler(context, tokenService, currentUserMock.Object);

        // Attempt to pass user2's token: must NOT revoke user2's token
        await handler.Handle(new LogoutCommand(u2Raw), CancellationToken.None);
        (await context.RefreshTokens.FirstAsync(t => t.UserId == user2.Id)).IsRevoked.Should().BeFalse();

        // Revoke specific u1 token
        await handler.Handle(new LogoutCommand(u1RawA), CancellationToken.None);
        (await context.RefreshTokens.FirstAsync(t => t.TokenHash == tokenService.HashToken(u1RawA))).IsRevoked.Should().BeTrue();
        (await context.RefreshTokens.FirstAsync(t => t.TokenHash == tokenService.HashToken(u1RawB))).IsRevoked.Should().BeFalse();

        // Null token revokes remaining active tokens for u1
        await handler.Handle(new LogoutCommand(null), CancellationToken.None);
        (await context.RefreshTokens.FirstAsync(t => t.TokenHash == tokenService.HashToken(u1RawB))).IsRevoked.Should().BeTrue();
    }

    [Fact]
    public async Task ChangePasswordAndRevokeSession_ShouldRevokeRefreshTokens()
    {
        using var context = CreateDbContext();
        var (user, _, _) = await SeedActiveUserAsync(context);
        var tokenService = new JwtTokenService(BuildJwtConfig());

        var session1 = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = tokenService.HashToken(tokenService.GenerateRefreshToken()),
            ExpiresAt = DateTime.UtcNow.AddDays(7)
        };
        var session2 = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = tokenService.HashToken(tokenService.GenerateRefreshToken()),
            ExpiresAt = DateTime.UtcNow.AddDays(7)
        };
        context.RefreshTokens.AddRange(session1, session2);
        await context.SaveChangesAsync();

        var currentUserMock = new Mock<ICurrentUserService>();
        currentUserMock.Setup(c => c.UserId).Returns(user.Id);

        var revokeHandler = new RevokeSessionCommandHandler(context, currentUserMock.Object);
        var revokeRes = await revokeHandler.Handle(new RevokeSessionCommand(session1.Id.ToString()), CancellationToken.None);
        revokeRes.IsSuccess.Should().BeTrue();
        (await context.RefreshTokens.FirstAsync(t => t.Id == session1.Id)).IsRevoked.Should().BeTrue();
        (await context.RefreshTokens.FirstAsync(t => t.Id == session2.Id)).IsRevoked.Should().BeFalse();

        var hasherMock = new Mock<IPasswordHasher>();
        hasherMock.Setup(h => h.VerifyPassword(It.IsAny<string>(), It.IsAny<string>())).Returns(true);
        hasherMock.Setup(h => h.HashPassword(It.IsAny<string>())).Returns("hashed_NewPass@123");

        var changeHandler = new ChangePasswordCommandHandler(context, currentUserMock.Object, hasherMock.Object);
        var changeRes = await changeHandler.Handle(new ChangePasswordCommand("Password@123", "NewPass@123"), CancellationToken.None);
        changeRes.IsSuccess.Should().BeTrue();
        (await context.RefreshTokens.FirstAsync(t => t.Id == session2.Id)).IsRevoked.Should().BeTrue();
    }
}

