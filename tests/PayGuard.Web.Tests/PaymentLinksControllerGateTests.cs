using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Shared.DTOs;
using PayGuard.Web.Controllers;

namespace PayGuard.Web.Tests;

/// <summary>
/// Verifies the seller-only gate on payment-link creation (the seller's
/// escrow-creation path). The gate short-circuits before any service is
/// touched, so the heavy service dependencies are intentionally left null.
/// </summary>
public class PaymentLinksControllerGateTests
{
    [Fact]
    public async Task CreateLink_WhenUserIsNotSeller_ReturnsForbid()
    {
        var controller = new PaymentLinksController(null!, null!, null!, null!, null!);
        var identity = new System.Security.Claims.ClaimsIdentity(new[]
        {
            new System.Security.Claims.Claim(
                System.Security.Claims.ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())
        }, "test");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(identity)
            }
        };

        var result = await controller.CreateLink(new CreatePaymentLinkRequest(
            "Wireless headphones",
            "Detailed description for the wireless headphones item",
            "Electronics",
            1, 12000m, "NGN", null, 48, null, 0));

        Assert.IsType<ForbidResult>(result);
    }
}
