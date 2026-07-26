using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Route convention that prepends <c>api/v1/</c> to all controller routes.
/// </summary>
public class VersionPrefixConvention : IControllerModelConvention
{
    private const string VersionSegment = "v1/";

    private static readonly HashSet<string> ExcludedControllers =
    [
        "Health",
    ];

    public void Apply(ControllerModel controller)
    {
        if (controller.Selectors.Count == 0)
            return;

        if (ExcludedControllers.Contains(controller.ControllerName, StringComparer.OrdinalIgnoreCase))
            return;

        foreach (var selector in controller.Selectors)
        {
            if (selector.AttributeRouteModel?.Template is not null)
            {
                var template = selector.AttributeRouteModel.Template;

                if (template.StartsWith("api/", StringComparison.OrdinalIgnoreCase) &&
                    !template.StartsWith("api/v", StringComparison.OrdinalIgnoreCase))
                {
                    selector.AttributeRouteModel.Template = template.Insert(4, VersionSegment);
                }
            }
        }
    }
}
