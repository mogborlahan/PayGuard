using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Base controller for all authenticated PayGuard Admin controllers.
/// Provides shared helper methods like <see cref="GetUserId()"/>.
/// </summary>
public abstract class AdminBaseController : Controller
{
    protected Guid GetUserId()
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier);
        return Guid.Parse(claim?.Value ?? throw new UnauthorizedAccessException("User identifier is missing from the authentication token."));
    }
}
