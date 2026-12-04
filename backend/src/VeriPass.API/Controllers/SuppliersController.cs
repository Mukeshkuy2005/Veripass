using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VeriPass.Application.Common.Interfaces;
using VeriPass.Application.Relationships;
using VeriPass.Application.Suppliers;

namespace VeriPass.API.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
[Authorize(Roles = "BUYER,ADMIN,VERIFIER")]
public class SuppliersController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly ICurrentUserService _currentUserService;

    public SuppliersController(IMediator mediator, ICurrentUserService currentUserService)
    {
        _mediator = mediator;
        _currentUserService = currentUserService;
    }

    private bool IsRestrictedBuyer()
    {
        var roles = _currentUserService.Roles;
        if (roles.Count == 0)
            return false;

        var isBuyer = roles.Any(r => string.Equals(r, "BUYER", StringComparison.OrdinalIgnoreCase));
        var isPrivileged = roles.Any(r =>
            string.Equals(r, "ADMIN", StringComparison.OrdinalIgnoreCase)
            || string.Equals(r, "SYSTEM_ADMIN", StringComparison.OrdinalIgnoreCase)
            || string.Equals(r, "VERIFIER", StringComparison.OrdinalIgnoreCase));

        return isBuyer && !isPrivileged;
    }

    [HttpGet]
    public async Task<IActionResult> GetSuppliers(
        [FromQuery] string? query,
        [FromQuery] string? industry,
        [FromQuery] string? state,
        [FromQuery] int? minTrustScore,
        [FromQuery] string? credential,
        [FromQuery] string? verificationStatus,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] bool? buyerOnly = null)
    {
        var isRestrictedBuyer = IsRestrictedBuyer();
        var isBuyerOnly = isRestrictedBuyer ? true : (buyerOnly ?? false);
        var result = await _mediator.Send(new SearchSuppliersQuery(
            query,
            state,
            industry,
            minTrustScore,
            credential,
            verificationStatus,
            page,
            pageSize,
            isBuyerOnly,
            MaskPan: isRestrictedBuyer));
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    [HttpGet("{businessId:guid}")]
    public async Task<IActionResult> GetSupplier(Guid businessId)
    {
        var isRestrictedBuyer = IsRestrictedBuyer();
        var result = await _mediator.Send(new GetSupplierByIdQuery(
            businessId,
            BuyerOnly: isRestrictedBuyer,
            MaskPan: isRestrictedBuyer));
        return result.IsSuccess ? Ok(result.Value) : NotFound(new { message = result.Error });
    }

    [HttpGet("search")]
    public async Task<IActionResult> Search(
        [FromQuery] string? query,
        [FromQuery] string? industry,
        [FromQuery] string? state,
        [FromQuery] int? minTrustScore,
        [FromQuery] string? requiredCredential,
        [FromQuery] string? verificationStatus,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] bool? buyerOnly = null)
    {
        var isRestrictedBuyer = IsRestrictedBuyer();
        var isBuyerOnly = isRestrictedBuyer ? true : (buyerOnly ?? false);
        var result = await _mediator.Send(new SearchSuppliersQuery(
            query,
            state,
            industry,
            minTrustScore,
            requiredCredential,
            verificationStatus,
            page,
            pageSize,
            isBuyerOnly,
            MaskPan: isRestrictedBuyer));
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    // GET /api/v1/suppliers/compare?businessIds=id1,id2
    [HttpGet("compare")]
    public async Task<IActionResult> CompareGet([FromQuery] string businessIds)
    {
        var ids = new List<Guid>();
        if (!string.IsNullOrWhiteSpace(businessIds))
        {
            foreach (var part in businessIds.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (Guid.TryParse(part.Trim(), out var g)) ids.Add(g);
            }
        }
        var isRestrictedBuyer = IsRestrictedBuyer();
        var result = await _mediator.Send(new CompareSuppliersQuery(
            ids,
            BuyerOnly: isRestrictedBuyer,
            MaskPan: isRestrictedBuyer));
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    [HttpPost("compare")]
    public async Task<IActionResult> Compare([FromBody] List<Guid> businessIds)
    {
        var isRestrictedBuyer = IsRestrictedBuyer();
        var result = await _mediator.Send(new CompareSuppliersQuery(
            businessIds,
            BuyerOnly: isRestrictedBuyer,
            MaskPan: isRestrictedBuyer));
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }
}
