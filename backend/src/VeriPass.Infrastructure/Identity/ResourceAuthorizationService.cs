
using Microsoft.EntityFrameworkCore;
using VeriPass.Application.Common.Interfaces;
using VeriPass.Domain.Common;
using VeriPass.Domain.Enums;

namespace VeriPass.Infrastructure.Identity;

public class ResourceAuthorizationService : IResourceAuthorizationService
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;

    public ResourceAuthorizationService(IApplicationDbContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public bool IsAdmin => IsInRole("ADMIN", "SYSTEM_ADMIN");

    public bool IsVerifierOrAdmin => IsInRole("VERIFIER", "ADMIN", "SYSTEM_ADMIN");

    public bool IsInRole(params string[] roles)
    {
        if (_currentUserService.Roles == null || _currentUserService.Roles.Count == 0)
            return false;

        return _currentUserService.Roles.Any(r =>
            roles.Any(target => string.Equals(r, target, StringComparison.OrdinalIgnoreCase)));
    }

    public Task<bool> CanAccessOrganizationAsync(Guid organizationId, CancellationToken cancellationToken = default)
    {
        if (IsAdmin) return Task.FromResult(true);
        return Task.FromResult(_currentUserService.OrganizationId.HasValue && _currentUserService.OrganizationId.Value == organizationId);
    }

    public async Task<bool> CanAccessBusinessAsync(
        Guid businessOrOrgId,
        bool allowVerifierRead = false,
        bool allowBuyerRead = false,
        CancellationToken cancellationToken = default)
    {
        if (IsAdmin) return true;
        if (allowVerifierRead && IsVerifierOrAdmin) return true;
        if (!_currentUserService.OrganizationId.HasValue) return false;
        var orgId = _currentUserService.OrganizationId.Value;

        if (allowBuyerRead && IsInRole("BUYER"))
        {
            return await _context.Businesses
                .AsNoTracking()
                .AnyAsync(b =>
                    (b.Id == businessOrOrgId || b.OrganizationId == businessOrOrgId || (b.Passport != null && b.Passport.Id == businessOrOrgId))
                    && (
                        b.OrganizationId == orgId
                        || (b.Organization != null
                            && (b.Organization.Type == OrganizationType.SUPPLIER || b.Organization.Type == OrganizationType.BOTH)
                            && ((b.TrustScore != null && b.TrustScore.OverallScore > SupplierRiskPolicy.BuyerEligibilityThreshold)
                                || (b.Passport != null && b.Passport.VerificationScore > SupplierRiskPolicy.BuyerEligibilityThreshold)))
                    ),
                    cancellationToken);
        }

        return await _context.Businesses
            .AsNoTracking()
            .AnyAsync(b =>
                (b.Id == businessOrOrgId || b.OrganizationId == businessOrOrgId || (b.Passport != null && b.Passport.Id == businessOrOrgId))
                && b.OrganizationId == orgId,
                cancellationToken);
    }

    public async Task<bool> CanAccessDocumentAsync(Guid documentId, bool requireOwnerOrAdmin = false, CancellationToken cancellationToken = default)
    {
        if (IsAdmin) return true;
        if (!requireOwnerOrAdmin && IsVerifierOrAdmin) return true;
        if (!_currentUserService.OrganizationId.HasValue) return false;

        var orgId = _currentUserService.OrganizationId.Value;
        return await _context.Documents
            .AsNoTracking()
            .AnyAsync(d => d.Id == documentId && d.Business != null && d.Business.OrganizationId == orgId, cancellationToken);
    }

    public async Task<bool> CanAccessDocumentByStorageKeyAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(storageKey)) return false;
        if (IsAdmin || IsVerifierOrAdmin) return true;
        if (!_currentUserService.OrganizationId.HasValue) return false;

        var orgId = _currentUserService.OrganizationId.Value;
        var directMatch = await _context.Documents
            .AsNoTracking()
            .AnyAsync(d => d.StorageKey == storageKey && d.Business != null && d.Business.OrganizationId == orgId, cancellationToken);

        if (directMatch) return true;

        return await _context.DocumentVersions
            .AsNoTracking()
            .AnyAsync(v => v.StorageKey == storageKey && v.Document != null && v.Document.Business != null && v.Document.Business.OrganizationId == orgId, cancellationToken);
    }

    public async Task<bool> CanAccessDirectorAsync(Guid directorId, CancellationToken cancellationToken = default)
    {
        if (IsAdmin) return true;
        if (!_currentUserService.OrganizationId.HasValue) return false;
        var orgId = _currentUserService.OrganizationId.Value;

        return await _context.Directors
            .AsNoTracking()
            .AnyAsync(d => d.Id == directorId && d.Business != null && d.Business.OrganizationId == orgId, cancellationToken);
    }

    public async Task<bool> CanAccessShortlistAsync(Guid shortlistId, CancellationToken cancellationToken = default)
    {
        if (IsAdmin) return true;
        if (!_currentUserService.OrganizationId.HasValue) return false;
        var orgId = _currentUserService.OrganizationId.Value;

        return await _context.SupplierShortlists
            .AsNoTracking()
            .AnyAsync(s => s.Id == shortlistId && s.BuyerOrganizationId == orgId, cancellationToken);
    }

    public async Task<bool> CanAccessRelationshipAsync(Guid relationshipId, bool buyerOnly = false, CancellationToken cancellationToken = default)
    {
        if (IsAdmin) return true;
        if (!_currentUserService.OrganizationId.HasValue) return false;
        var orgId = _currentUserService.OrganizationId.Value;

        return await _context.BuyerSupplierRelationships
            .AsNoTracking()
            .AnyAsync(r => r.Id == relationshipId
                && (r.BuyerOrganizationId == orgId || (!buyerOnly && r.SupplierBusiness != null && r.SupplierBusiness.OrganizationId == orgId)),
                cancellationToken);
    }

    public async Task<bool> CanAccessVerificationRequestAsync(Guid requestId, bool supplierOnly = false, bool buyerOnly = false, CancellationToken cancellationToken = default)
    {
        if (IsAdmin) return true;
        if (!_currentUserService.OrganizationId.HasValue) return false;
        var orgId = _currentUserService.OrganizationId.Value;

        return await _context.VerificationRequests
            .AsNoTracking()
            .AnyAsync(vr => vr.Id == requestId &&
                ((!supplierOnly && vr.BuyerOrganizationId == orgId)
                 || (!buyerOnly && vr.SupplierBusiness != null && vr.SupplierBusiness.OrganizationId == orgId)),
                cancellationToken);
    }

    public async Task<bool> CanAccessPassportAsync(Guid passportOrBusinessId, bool requireOwnerOrAdmin = true, CancellationToken cancellationToken = default)
    {
        if (IsAdmin) return true;
        if (!requireOwnerOrAdmin && IsVerifierOrAdmin) return true;
        if (!_currentUserService.OrganizationId.HasValue) return false;
        var orgId = _currentUserService.OrganizationId.Value;

        if (!requireOwnerOrAdmin && IsInRole("BUYER"))
        {
            return await _context.BusinessPassports
                .AsNoTracking()
                .AnyAsync(p =>
                    (p.Id == passportOrBusinessId || p.BusinessId == passportOrBusinessId || (p.Business != null && p.Business.OrganizationId == passportOrBusinessId))
                    && p.Business != null
                    && (
                        p.Business.OrganizationId == orgId
                        || (p.Status == "ACTIVE"
                            && p.Business.Organization != null
                            && (p.Business.Organization.Type == OrganizationType.SUPPLIER || p.Business.Organization.Type == OrganizationType.BOTH)
                            && (p.VerificationScore > SupplierRiskPolicy.BuyerEligibilityThreshold
                                || (p.Business.TrustScore != null && p.Business.TrustScore.OverallScore > SupplierRiskPolicy.BuyerEligibilityThreshold)))
                    ),
                    cancellationToken);
        }

        return await _context.BusinessPassports
            .AsNoTracking()
            .AnyAsync(p =>
                (p.Id == passportOrBusinessId || p.BusinessId == passportOrBusinessId || (p.Business != null && p.Business.OrganizationId == passportOrBusinessId))
                && p.Business != null
                && p.Business.OrganizationId == orgId,
                cancellationToken);
    }

    public async Task<bool> CanAccessCredentialAsync(Guid credentialId, CancellationToken cancellationToken = default)
    {
        if (IsAdmin) return true;
        if (!_currentUserService.OrganizationId.HasValue) return false;
        var orgId = _currentUserService.OrganizationId.Value;

        return await _context.Credentials
            .AsNoTracking()
            .AnyAsync(c => c.Id == credentialId && c.Business != null && c.Business.OrganizationId == orgId, cancellationToken);
    }

    public async Task<bool> CanAccessComplianceEventAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        if (IsAdmin) return true;
        if (!_currentUserService.OrganizationId.HasValue) return false;
        var orgId = _currentUserService.OrganizationId.Value;

        return await _context.ComplianceEvents
            .AsNoTracking()
            .AnyAsync(e => e.Id == eventId && e.Business != null && e.Business.OrganizationId == orgId, cancellationToken);
    }

    public async Task<bool> CanAccessDisputeAsync(Guid disputeId, CancellationToken cancellationToken = default)
    {
        if (IsAdmin || IsVerifierOrAdmin) return true;
        if (!_currentUserService.OrganizationId.HasValue) return false;
        var orgId = _currentUserService.OrganizationId.Value;

        return await _context.Disputes
            .AsNoTracking()
            .AnyAsync(d => d.Id == disputeId && d.Business != null && d.Business.OrganizationId == orgId, cancellationToken);
    }
}

