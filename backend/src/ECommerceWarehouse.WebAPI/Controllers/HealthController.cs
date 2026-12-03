using Microsoft.AspNetCore.Mvc;

namespace ECommerceWarehouse.WebAPI.Controllers;

[ApiController]
[Route("api/health")]
[Route("api/v1/health")]
public class HealthController : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult GetHealth()
    {
        return Ok(new
        {
            status = "Healthy",
            message = "ECommerceWarehouse API is running"
        });
    }
}
