using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using PayGuard.Shared.DTOs;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Tests;

public class RequireRoleAttributeTests
{
    // ── Helpers ──────────────────────────────────────────────────────────

    private static (ActionExecutingContext context, ActionExecutionDelegate next)
        CreateContext(string? role, params Claim[] additionalClaims)
    {
        var claims = new List<Claim>();
        if (role is not null)
            claims.Add(new Claim(ClaimTypes.Role, role));
        claims.AddRange(additionalClaims);

        var identity = new ClaimsIdentity(claims, "test");
        var principal = new ClaimsPrincipal(identity);

        var httpContext = new DefaultHttpContext { User = principal };

        var actionContext = new ActionContext(
            httpContext,
            new RouteData(),
            new ActionDescriptor());

        var executingContext = new ActionExecutingContext(
            actionContext,
            new List<IFilterMetadata>(),
            new Dictionary<string, object?>(),
            new object());

        ActionExecutionDelegate next = () =>
            Task.FromResult(new ActionExecutedContext(
                actionContext,
                new List<IFilterMetadata>(),
                new object()));

        return (executingContext, next);
    }

    private static ErrorResponse? GetErrorResponse(ActionExecutingContext context)
    {
        return (context.Result as ObjectResult)?.Value as ErrorResponse;
    }

    // ── Happy Path ───────────────────────────────────────────────────────

    [Fact]
    public async Task OnActionExecutionAsync_WhenUserHasRequiredRole_CallsNext()
    {
        var (ctx, next) = CreateContext("Seller");

        var filter = new RequireRoleAttribute("Seller");
        await filter.OnActionExecutionAsync(ctx, next);

        Assert.Null(ctx.Result); // No error → next was called
    }

    // ── Missing Role ─────────────────────────────────────────────────────

    [Fact]
    public async Task OnActionExecutionAsync_WhenUserHasNoRoleClaim_Returns403()
    {
        var (ctx, next) = CreateContext(null);

        var filter = new RequireRoleAttribute("Seller");
        await filter.OnActionExecutionAsync(ctx, next);

        var error = GetErrorResponse(ctx);
        Assert.NotNull(error);
        Assert.Equal(403, error!.StatusCode);
        Assert.Contains("Seller", error.Error);
    }

    [Fact]
    public async Task OnActionExecutionAsync_WhenUserHasDifferentRole_Returns403()
    {
        var (ctx, next) = CreateContext("Buyer");

        var filter = new RequireRoleAttribute("Seller");
        await filter.OnActionExecutionAsync(ctx, next);

        var error = GetErrorResponse(ctx);
        Assert.NotNull(error);
        Assert.Equal(403, error!.StatusCode);
        Assert.Contains("Seller", error.Error);
    }

    [Fact]
    public async Task OnActionExecutionAsync_WhenUserHasAdminRole_Returns403()
    {
        var (ctx, next) = CreateContext("Admin");

        var filter = new RequireRoleAttribute("Seller");
        await filter.OnActionExecutionAsync(ctx, next);

        var error = GetErrorResponse(ctx);
        Assert.NotNull(error);
        Assert.Equal(403, error!.StatusCode);
        Assert.Contains("Seller", error.Error);
    }

    // ── Case Sensitivity ─────────────────────────────────────────────────

    [Fact]
    public async Task OnActionExecutionAsync_RoleComparisonIsCaseSensitive()
    {
        var (ctx, next) = CreateContext("seller"); // lowercase

        var filter = new RequireRoleAttribute("Seller");
        await filter.OnActionExecutionAsync(ctx, next);

        var error = GetErrorResponse(ctx);
        Assert.NotNull(error);
        Assert.Equal(403, error!.StatusCode);
    }

    // ── Attribute Metadata ───────────────────────────────────────────────

    [Fact]
    public void Constructor_StoresRequiredRole()
    {
        var filter = new RequireRoleAttribute("Seller");
        Assert.Equal("Seller", filter.RequiredRole);
    }
}
