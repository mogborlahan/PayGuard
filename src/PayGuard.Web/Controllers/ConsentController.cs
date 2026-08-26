using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Shared.Consent;
using PayGuard.Shared.DTOs;

namespace PayGuard.Web.Controllers;

[ApiController]
[Route("api/consent")]
public class ConsentController : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("current")]
    [ProducesResponseType(typeof(ConsentContractResponse), StatusCodes.Status200OK)]
    public IActionResult GetCurrent()
    {
        return Ok(new ConsentContractResponse(
            AcceptanceUsageContract.Title,
            AcceptanceUsageContract.Version,
            AcceptanceUsageContract.EffectiveDate,
            AcceptanceUsageContract.FaceMatchMinimumPercent,
            AcceptanceUsageContract.Sections
                .Select(section => new ConsentSectionResponse(section.Heading, section.Body))
                .ToList()));
    }
}
