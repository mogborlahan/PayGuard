using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Base controller for all authenticated PayGuard controllers.
/// Provides shared helper methods like <see cref="GetUserId()"/> to
/// eliminate duplication across controller classes.
///
/// Note: <c>[ApiController]</c> is intentionally NOT placed here — each
/// derived controller declares it explicitly for clarity, and some
/// controllers (like AuthController) may have different attribute combinations.
/// </summary>
public abstract class BaseController : ControllerBase
{
    /// <summary>
    /// Extracts the authenticated user's ID from the JWT claims.
    /// Uses <see cref="ClaimTypes.NameIdentifier"/> which is set during
    /// JWT token generation in <c>JwtService.GenerateAccessTokenAsync</c>.
    /// </summary>
    /// <returns>The authenticated user's GUID.</returns>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown if the NameIdentifier claim is missing (should not happen
    /// for properly authenticated requests).
    /// </exception>
    protected Guid GetUserId()
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier);
        return Guid.Parse(claim?.Value ?? throw new UnauthorizedAccessException("User identifier is missing from the authentication token."));
    }
}
