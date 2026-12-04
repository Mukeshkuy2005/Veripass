namespace VeriPass.Application.Common.Interfaces;

public interface IResourceAuthorizationService
{
    bool IsAdmin { get; }
    bool IsVerifierOrAdmin { get; }
    bool IsInRole(params string[] roles);

    Task<bool> CanAccessOrganizationAsync(Guid organizationId, CancellationToken cancellationToken = default);
    Task<bool> CanAccessBusinessAsync(Guid businessOrOrgId, bool allowVerifierRead = false, bool allowBuyerRead = false, CancellationToken cancellationToken = default);
    Task<bool> CanAccessDocumentAsync(Guid documentId, bool requireOwnerOrAdmin = false, CancellationToken cancellationToken = default);
    Task<bool> CanAccessDocumentByStorageKeyAsync(string storageKey, CancellationToken cancellationToken = default);
    Task<bool> CanAccessDirectorAsync(Guid directorId, CancellationToken cancellationToken = default);
    Task<bool> CanAccessShortlistAsync(Guid shortlistId, CancellationToken cancellationToken = default);
    Task<bool> CanAccessRelationshipAsync(Guid relationshipId, bool buyerOnly = false, CancellationToken cancellationToken = default);
    Task<bool> CanAccessVerificationRequestAsync(Guid requestId, bool supplierOnly = false, bool buyerOnly = false, CancellationToken cancellationToken = default);
    Task<bool> CanAccessPassportAsync(Guid passportOrBusinessId, bool requireOwnerOrAdmin = true, CancellationToken cancellationToken = default);
    Task<bool> CanAccessCredentialAsync(Guid credentialId, CancellationToken cancellationToken = default);
    Task<bool> CanAccessComplianceEventAsync(Guid eventId, CancellationToken cancellationToken = default);
    Task<bool> CanAccessDisputeAsync(Guid disputeId, CancellationToken cancellationToken = default);
}

