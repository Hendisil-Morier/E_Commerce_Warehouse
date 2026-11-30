using ECommerceWarehouse.Application.DTOs.Shipping;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ECommerceWarehouse.WebAPI.Controllers.Admin;

[ApiController]
[Route("api/v1/admin/shipping-rates")]
[Authorize(Policy = RoleNames.Admin)]
[Produces("application/json")]
public class AdminShippingRatesController : ControllerBase
{
    private readonly IShippingRateService _shippingRateService;

    public AdminShippingRatesController(IShippingRateService shippingRateService)
    {
        _shippingRateService = shippingRateService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(List<ShippingRateDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
        => Ok(await _shippingRateService.GetAllAsync(cancellationToken));

    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(ShippingRateDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(
        int id,
        [FromBody] UpdateShippingRateRequestDto request,
        CancellationToken cancellationToken)
        => Ok(await _shippingRateService.UpdateAsync(id, request, cancellationToken));
}
