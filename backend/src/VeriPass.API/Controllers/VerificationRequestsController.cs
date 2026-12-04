using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VeriPass.Application.Common.Interfaces;
using VeriPass.Application.Relationships;

namespace VeriPass.API.Controllers;

[ApiController]
[Route("api/v1/verification-requests")]
[Authorize]
public class VerificationRequestsController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly ICurrentUserService _currentUserService;
    private readonly IApplicationDbContext _context;
    private readonly IResourceAuthorizationService _authz;

    public VerificationRequestsController(
        IMediator mediator, 
        ICurrentUserService currentUserService,
        IApplicationDbContext context,
        IResourceAuthorizationService authz)
    {
        _mediator = mediator;
        _currentUserService = currentUserService;
        _context = context;
        _authz = authz;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] string? businessId, [FromQuery] string? buyerOrganizationId)
    {
        Guid? parsedBizId = null;
        if (!string.IsNullOrWhiteSpace(businessId))
        {
            if (Guid.TryParse(businessId, out var g)) parsedBizId = g;
            else
            {
                var biz = await _context.Businesses.FirstOrDefaultAsync(b => b.BusinessIdNumber == businessId || (b.Passport != null && b.Passport.PassportNumber == businessId));
                parsedBizId = biz?.Id;
            }
        }

        Guid? parsedBuyerOrgId = null;
        if (!string.IsNullOrWhiteSpace(buyerOrganizationId) && Guid.TryParse(buyerOrganizationId, out var bOrgId))
        {
            parsedBuyerOrgId = bOrgId;
        }

        if (!_authz.IsVerifierOrAdmin)
        {
            if (parsedBizId.HasValue && !await _authz.CanAccessBusinessAsync(parsedBizId.Value, allowVerifierRead: false, cancellationToken: HttpContext.RequestAborted))
                return Forbid();
            if (parsedBuyerOrgId.HasValue && !await _authz.CanAccessOrganizationAsync(parsedBuyerOrgId.Value, HttpContext.RequestAborted))
                return Forbid();
            if (!parsedBizId.HasValue && !parsedBuyerOrgId.HasValue && !_currentUserService.OrganizationId.HasValue)
                return Unauthorized();
        }

        var effectiveBuyerOrgId = parsedBuyerOrgId ?? (parsedBizId.HasValue ? null : _currentUserService.OrganizationId);
        var result = await _mediator.Send(new GetAllVerificationRequestsQuery(parsedBizId, effectiveBuyerOrgId));
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        if (!await _authz.CanAccessVerificationRequestAsync(id, cancellationToken: HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(new GetVerificationRequestByIdQuery(id));
        return result.IsSuccess ? Ok(result.Value) : NotFound(new { message = result.Error });
    }

    [HttpPost]
    [Authorize(Roles = "BUYER,ADMIN")]
    public async Task<IActionResult> Create([FromBody] CreateVerificationRequestDto dto)
    {
        var buyerOrgId = _authz.IsAdmin
            ? (dto.BuyerOrganizationId ?? _currentUserService.OrganizationId)
            : _currentUserService.OrganizationId;
        var userId = _authz.IsAdmin
            ? (dto.RequestedByUserId ?? _currentUserService.UserId)
            : _currentUserService.UserId;

        if (!buyerOrgId.HasValue || !userId.HasValue)
        {
            return Unauthorized();
        }

        if (dto.BuyerOrganizationId.HasValue && dto.BuyerOrganizationId.Value != buyerOrgId.Value && !_authz.IsAdmin)
            return Forbid();

        var command = new CreateVerificationRequestCommand(
            buyerOrgId.Value,
            dto.SupplierBusinessId,
            userId.Value,
            dto.RequestedItems ?? new List<string>(),
            dto.Reason,
            dto.RequestType ?? "CREDENTIAL_UPDATE"
        );

        var result = await _mediator.Send(command);
        return result.IsSuccess ? Ok(new { requestId = result.Value }) : BadRequest(new { message = result.Error });
    }

    [HttpPost("{id}/approve")]
    public async Task<IActionResult> Approve(Guid id, [FromBody] VerificationRequestResponse? body)
    {
        if (!await _authz.CanAccessVerificationRequestAsync(id, supplierOnly: true, cancellationToken: HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(new ApproveVerificationRequestCommand(id, body?.Notes));
        return result.IsSuccess ? Ok(new { success = true }) : BadRequest(new { message = result.Error });
    }

    [HttpPost("{id}/reject")]
    public async Task<IActionResult> Reject(Guid id, [FromBody] VerificationRequestResponse? body)
    {
        if (!await _authz.CanAccessVerificationRequestAsync(id, supplierOnly: true, cancellationToken: HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(new RejectVerificationRequestCommand(id, body?.Notes));
        return result.IsSuccess ? Ok(new { success = true }) : BadRequest(new { message = result.Error });
    }

    [HttpPost("{id}/cancel")]
    public async Task<IActionResult> Cancel(Guid id)
    {
        if (!await _authz.CanAccessVerificationRequestAsync(id, buyerOnly: true, cancellationToken: HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(new CancelVerificationRequestCommand(id));
        return result.IsSuccess ? Ok(new { success = true }) : BadRequest(new { message = result.Error });
    }

    public record VerificationRequestResponse(string? Notes);

    public record CreateVerificationRequestDto(
        Guid? BuyerOrganizationId,
        Guid SupplierBusinessId,
        Guid? RequestedByUserId,
        List<string>? RequestedItems,
        string? Reason,
        string? RequestType);
}
