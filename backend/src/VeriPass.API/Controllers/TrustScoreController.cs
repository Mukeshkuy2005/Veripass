using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VeriPass.Application.Common.Interfaces;
using VeriPass.Application.TrustScore;
using VeriPass.Application.Verification;

namespace VeriPass.API.Controllers;

[ApiController]
[Route("api/v1/trust-score")]
[Authorize]
public class TrustScoreController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly IResourceAuthorizationService _authz;

    public TrustScoreController(IMediator mediator, IResourceAuthorizationService authz)
    {
        _mediator = mediator;
        _authz = authz;
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetTrustScore(Guid id)
    {
        if (!await _authz.CanAccessBusinessAsync(id, allowVerifierRead: true, allowBuyerRead: true, cancellationToken: HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(new VeriPass.Application.Verification.GetTrustScoreQuery(id));
        return result.IsSuccess ? Ok(result.Value) : NotFound(new { message = result.Error });
    }

    [HttpGet("{businessId:guid}/history")]
    public async Task<IActionResult> GetTrustScoreHistory(Guid businessId)
    {
        if (!await _authz.CanAccessBusinessAsync(businessId, allowVerifierRead: true, allowBuyerRead: true, cancellationToken: HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(new GetTrustScoreHistoryQuery(businessId));
        return result.IsSuccess ? Ok(result.Value) : NotFound(new { message = result.Error });
    }

    [HttpPost("{id:guid}/recalculate")]
    public async Task<IActionResult> Recalculate(Guid id)
    {
        if (!await _authz.CanAccessBusinessAsync(id, allowVerifierRead: true, cancellationToken: HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(new RecalculateTrustScoreCommand(id));
        return result.IsSuccess ? Ok(new { success = true }) : BadRequest(new { message = result.Error });
    }
}
