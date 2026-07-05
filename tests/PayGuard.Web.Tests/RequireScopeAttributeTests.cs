using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;
using Moq;
using PayGuard.Web.DTOs;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Tests;

public class RequireScopeAttributeTests
{
    // ── Helpers ──────────────────────────────────────────────────────────

    private static (ActionExecutingContext context, ActionExecutionDelegate next)
        CreateContext(string? scopeClaimValue, params Claim[] additionalClaims)
    {
        var claims = new List<Claim>();
        if (scopeClaimValue is not null)
            claims.Add(new Claim("scope", scopeClaimValue));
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

        var invoked = false;
        ActionExecutionDelegate next = () =>
        {
            invoked = true;
            return Task.FromResult(new ActionExecutedContext(
                actionContext,
                new List<IFilterMetadata>(),
                new object()));
        };

        return (executingContext, next);
    }

    private static ErrorResponse? GetErrorResponse(ActionExecutingContext context)
    {
        return (context.Result as ObjectResult)?.Value as ErrorResponse;
    }

    // ── Happy Path ───────────────────────────────────────────────────────

    [Fact]
    public async Task OnActionExecutionAsync_WhenScopeClaimContainsRequiredScope_CallsNext()
    {
        var (ctx, next) = CreateContext("escrow:release wallet:transfer notifications:read");

        var filter = new RequireScopeAttribute("escrow:release");
        await filter.OnActionExecutionAsync(ctx, next);

        Assert.Null(ctx.Result); // No error → next was called
    }

    [Fact]
    public async Task OnActionExecutionAsync_WhenSingleScopeMatches_CallsNext()
    {
        var (ctx, next) = CreateContext("wallet:withdraw");

        var filter = new RequireScopeAttribute("wallet:withdraw");
        await filter.OnActionExecutionAsync(ctx, next);

        Assert.Null(ctx.Result);
    }

    // ── Missing / Empty Scope ────────────────────────────────────────────

    [Fact]
    public async Task OnActionExecutionAsync_WhenNoScopeClaim_Returns403()
    {
        var (ctx, next) = CreateContext(null);

        var filter = new RequireScopeAttribute("escrow:release");
        await filter.OnActionExecutionAsync(ctx, next);

        var error = GetErrorResponse(ctx);
        Assert.NotNull(error);
        Assert.Equal(403, error!.StatusCode);
        Assert.Contains("No scopes found", error.Error);
    }

    [Fact]
    public async Task OnActionExecutionAsync_WhenScopeClaimIsEmpty_Returns403()
    {
        var (ctx, next) = CreateContext("");

        var filter = new RequireScopeAttribute("escrow:release");
        await filter.OnActionExecutionAsync(ctx, next);

        var error = GetErrorResponse(ctx);
        Assert.NotNull(error);
        Assert.Equal(403, error!.StatusCode);
        Assert.Contains("No scopes found", error.Error);
    }

    [Fact]
    public async Task OnActionExecutionAsync_WhenScopeClaimIsWhitespace_Returns403()
    {
        // Whitespace splits to an empty array, so the required scope
        // is not found — the filter returns 403 with the scope name.
        var (ctx, next) = CreateContext("   ");

        var filter = new RequireScopeAttribute("escrow:release");
        await filter.OnActionExecutionAsync(ctx, next);

        var error = GetErrorResponse(ctx);
        Assert.NotNull(error);
        Assert.Equal(403, error!.StatusCode);
        Assert.Contains("escrow:release", error.Error);
    }

    // ── Missing Required Scope ───────────────────────────────────────────

    [Fact]
    public async Task OnActionExecutionAsync_WhenRequiredScopeNotPresent_Returns403()
    {
        var (ctx, next) = CreateContext("notifications:read wallet:transfer");

        var filter = new RequireScopeAttribute("escrow:release");
        await filter.OnActionExecutionAsync(ctx, next);

        var error = GetErrorResponse(ctx);
        Assert.NotNull(error);
        Assert.Equal(403, error!.StatusCode);
        Assert.Contains("escrow:release", error.Error);
    }

    [Fact]
    public async Task OnActionExecutionAsync_WhenUserHasNoScopes_Returns403()
    {
        var (ctx, next) = CreateContext("");

        var filter = new RequireScopeAttribute("notifications:read");
        await filter.OnActionExecutionAsync(ctx, next);

        var error = GetErrorResponse(ctx);
        Assert.NotNull(error);
        Assert.Equal(403, error!.StatusCode);
    }

    // ── Case Sensitivity ─────────────────────────────────────────────────

    [Fact]
    public async Task OnActionExecutionAsync_ScopeComparisonIsCaseSensitive()
    {
        var (ctx, next) = CreateContext("Escrow:Release");

        var filter = new RequireScopeAttribute("escrow:release");
        await filter.OnActionExecutionAsync(ctx, next);

        var error = GetErrorResponse(ctx);
        Assert.NotNull(error);
        Assert.Equal(403, error!.StatusCode);
    }

    // ── Multiple Attributes (AND logic) ────────────────────────────────────

    [Fact]
    public async Task OnActionExecutionAsync_WithMultipleAttributes_AllMustPass()
    {
        var (ctx, next) = CreateContext("escrow:release wallet:transfer");

        var filter1 = new RequireScopeAttribute("escrow:release");
        var filter2 = new RequireScopeAttribute("wallet:transfer");

        // Simulate pipeline: first filter runs, then second
        await filter1.OnActionExecutionAsync(ctx, next);
        Assert.Null(ctx.Result); // first passes

        await filter2.OnActionExecutionAsync(ctx, next);
        Assert.Null(ctx.Result); // second passes
    }

    [Fact]
    public async Task OnActionExecutionAsync_WithMultipleAttributes_SecondFailsWhenMissing()
    {
        var (ctx, next) = CreateContext("escrow:release");

        var filter1 = new RequireScopeAttribute("escrow:release");
        var filter2 = new RequireScopeAttribute("wallet:transfer");

        await filter1.OnActionExecutionAsync(ctx, next);
        Assert.Null(ctx.Result);

        await filter2.OnActionExecutionAsync(ctx, next);

        var error = GetErrorResponse(ctx);
        Assert.NotNull(error);
        Assert.Equal(403, error!.StatusCode);
        Assert.Contains("wallet:transfer", error.Error);
    }

    // ── New Future Scopes ────────────────────────────────────────────────

    [Fact]
    public async Task OnActionExecutionAsync_NewFutureScopes_WorkCorrectly()
    {
        var (ctx, next) = CreateContext("notifications:read escrow:auto-release wallet:withdraw");

        // Each future scope should pass
        var filter1 = new RequireScopeAttribute("notifications:read");
        await filter1.OnActionExecutionAsync(ctx, next);
        Assert.Null(ctx.Result);

        var filter2 = new RequireScopeAttribute("escrow:auto-release");
        await filter2.OnActionExecutionAsync(ctx, next);
        Assert.Null(ctx.Result);

        var filter3 = new RequireScopeAttribute("wallet:withdraw");
        await filter3.OnActionExecutionAsync(ctx, next);
        Assert.Null(ctx.Result);
    }

    [Fact]
    public async Task OnActionExecutionAsync_NewFutureScope_MissingReturns403()
    {
        var (ctx, next) = CreateContext("escrow:release wallet:transfer");

        var filter = new RequireScopeAttribute("escrow:auto-release");
        await filter.OnActionExecutionAsync(ctx, next);

        var error = GetErrorResponse(ctx);
        Assert.NotNull(error);
        Assert.Equal(403, error!.StatusCode);
        Assert.Contains("escrow:auto-release", error.Error);
    }
}
