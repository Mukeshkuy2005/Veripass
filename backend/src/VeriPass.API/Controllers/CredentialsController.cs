using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VeriPass.Application.Common.Interfaces;
using VeriPass.Application.Credentials;

namespace VeriPass.API.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
[Authorize]
public class CredentialsController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly IResourceAuthorizationService _authz;

    public CredentialsController(IMediator mediator, IResourceAuthorizationService authz)
    {
        _mediator = mediator;
        _authz = authz;
    }

    [HttpGet("/api/v1/businesses/{businessId:guid}/credentials")]
    public async Task<IActionResult> GetBusinessCredentials(Guid businessId)
    {
        if (!await _authz.CanAccessBusinessAsync(businessId, allowVerifierRead: true, cancellationToken: HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(new GetCredentialsQuery(businessId));
        return result.IsSuccess ? Ok(result.Value) : NotFound(new { message = result.Error });
    }

    [HttpPost("/api/v1/businesses/{businessId:guid}/credentials")]
    public async Task<IActionResult> CreateCredentialForBusiness(Guid businessId, [FromBody] CreateBusinessCredentialRequest request)
    {
        if (!await _authz.CanAccessBusinessAsync(businessId, allowVerifierRead: false, cancellationToken: HttpContext.RequestAborted))
            return Forbid();
        var command = new CreateCredentialCommand(businessId, request.CredentialTypeId, request.CredentialNumber, request.Issuer, request.IssuedDate, request.ExpiryDate);
        var result = await _mediator.Send(command);
        return result.IsSuccess ? Ok(new { credentialId = result.Value }) : BadRequest(new { message = result.Error });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetCredential(Guid id)
    {
        if (!await _authz.CanAccessCredentialAsync(id, HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(new GetCredentialQuery(id));
        return result.IsSuccess ? Ok(result.Value) : NotFound(new { message = result.Error });
    }

    [HttpPost]
    public async Task<IActionResult> CreateCredential([FromBody] CreateCredentialCommand command)
    {
        if (!await _authz.CanAccessBusinessAsync(command.BusinessId, allowVerifierRead: false, cancellationToken: HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(command);
        return result.IsSuccess ? Ok(new { credentialId = result.Value }) : BadRequest(new { message = result.Error });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> UpdateCredential(Guid id, [FromBody] UpdateCredentialCommand command)
    {
        if (id != command.CredentialId) return BadRequest("Credential ID mismatch.");
        if (!await _authz.CanAccessCredentialAsync(id, HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(command);
        return result.IsSuccess ? Ok(new { success = true }) : BadRequest(new { message = result.Error });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> DeleteCredential(Guid id)
    {
        if (!await _authz.CanAccessCredentialAsync(id, HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(new DeleteCredentialCommand(id));
        return result.IsSuccess ? Ok(new { success = true }) : BadRequest(new { message = result.Error });
    }

    [HttpPost("{id:guid}/submit")]
    public async Task<IActionResult> SubmitCredential(Guid id)
    {
        if (!await _authz.CanAccessCredentialAsync(id, HttpContext.RequestAborted))
            return Forbid();
        var result = await _mediator.Send(new SubmitCredentialCommand(id));
        return result.IsSuccess ? Ok(new { success = true }) : BadRequest(new { message = result.Error });
    }

    [HttpPost("{id:guid}/verify")]
    [Authorize(Roles = "VERIFIER,ADMIN")]
    public async Task<IActionResult> VerifyCredential(Guid id)
    {
        var result = await _mediator.Send(new VerifyCredentialCommand(id));
        return result.IsSuccess ? Ok(new { success = true }) : BadRequest(new { message = result.Error });
    }

    public record CreateBusinessCredentialRequest(Guid CredentialTypeId, string CredentialNumber, string? Issuer, DateTime? IssuedDate, DateTime? ExpiryDate);
}
