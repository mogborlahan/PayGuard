using System.Reflection;
using PayGuard.Web.Controllers;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Tests;

/// <summary>
/// Verifies the seller-only gate wiring on payment-link creation (the seller's
/// escrow-creation path). The gate itself is enforced by RequireRoleAttribute
/// at the pipeline level (see RequireRoleAttributeTests); this test asserts the
/// CreateLink endpoint actually carries the seller-only attribute.
/// </summary>
public class PaymentLinksControllerGateTests
{
    [Fact]
    public void CreateLink_HasRequireRoleSellerAttribute()
    {
        var method = typeof(PaymentLinksController).GetMethod(nameof(PaymentLinksController.CreateLink))!;
        var attribute = method.GetCustomAttribute<RequireRoleAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal("Seller", attribute!.RequiredRole);
    }
}
