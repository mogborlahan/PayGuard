using System.Reflection;
using PayGuard.Web.Controllers;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Tests;

/// <summary>
/// Verifies the seller-only gate wiring on the mock escrow-creation endpoints
/// (CreateMockTransaction and RunAll — the latter's first step creates an escrow
/// via the same code path). The gate itself is enforced by RequireRoleAttribute at
/// the pipeline level (see RequireRoleAttributeTests); these tests assert the
/// endpoints actually carry the seller-only attribute.
/// </summary>
public class MockFlowControllerGateTests
{
    [Fact]
    public void CreateMockTransaction_HasRequireRoleSellerAttribute()
    {
        var method = typeof(MockFlowController).GetMethod(nameof(MockFlowController.CreateMockTransaction))!;
        var attribute = method.GetCustomAttribute<RequireRoleAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal("Seller", attribute!.RequiredRole);
    }

    [Fact]
    public void RunAll_HasRequireRoleSellerAttribute()
    {
        var method = typeof(MockFlowController).GetMethod(nameof(MockFlowController.RunAll))!;
        var attribute = method.GetCustomAttribute<RequireRoleAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal("Seller", attribute!.RequiredRole);
    }
}
