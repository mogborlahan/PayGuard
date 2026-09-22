using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Route convention that prepends <c>api/v1/</c> to all controller routes.
///
/// All existing controllers use <c>[Route("api/[controller]")]</c>, so this
/// convention transforms <c>/api/escrow</c> → <c>/api/v1/escrow</c>,
/// <c>/api/auth/register</c> → <c>/api/v1/auth/register</c>, etc.
///
/// Registration in Program.cs:
/// <code>
/// builder.Services.AddControllers(options =>
/// {
///     options.Conventions.Add(new VersionPrefixConvention());
/// });
/// </code>
///
/// When v2 is needed, add a condition here based on controller attributes,
/// or create a separate v2 convention class.
/// </summary>
public class VersionPrefixConvention : IControllerModelConvention
{
    private const string VersionSegment = "v1/";

    /// <summary>
    /// Controllers that should be excluded from API versioning.
    /// Webhook endpoints must maintain stable URLs configured in external systems (Paystack).
    /// Health endpoints should remain at stable paths for monitoring infrastructure.
    /// </summary>
    private static readonly HashSet<string> ExcludedControllers =
    [
        "PaystackWebhook",  // URL configured in Paystack dashboard — changing it breaks webhooks
        "IvrWebhook",       // URL handed to Twilio/Africa's Talking as callBackUrl — see DeliveryService
        "Health",           // Used by monitoring/uptime infrastructure
    ];

    public void Apply(ControllerModel controller)
    {
        if (controller.Selectors.Count == 0)
            return;

        // Skip excluded controllers
        if (ExcludedControllers.Contains(controller.ControllerName, StringComparer.OrdinalIgnoreCase))
            return;

        foreach (var selector in controller.Selectors)
        {
            if (selector.AttributeRouteModel?.Template is not null)
            {
                var template = selector.AttributeRouteModel.Template;

                // Only modify routes starting with "api/"
                if (template.StartsWith("api/", StringComparison.OrdinalIgnoreCase) &&
                    !template.StartsWith("api/v", StringComparison.OrdinalIgnoreCase))
                {
                    // Insert "v1/" after "api/"
                    selector.AttributeRouteModel.Template = template.Insert(4, VersionSegment);
                }
            }
        }
    }
}
