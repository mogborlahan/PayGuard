using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Filters;

namespace PayGuard.Web.Middleware;

/// <summary>
/// Action filter that sanitizes string input fields on POST/PUT/PATCH requests
/// to mitigate stored XSS (cross-site scripting) attacks. Strips or encodes
/// HTML tags from string properties of request DTOs.
///
/// Apply <c>[SkipSanitization]</c> to actions that must preserve raw input
/// (e.g., auth endpoints with passwords, webhook payloads).
///
/// This is defense-in-depth — the primary XSS protection comes from
/// Content-Security-Policy headers and framework-level encoding.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public class InputSanitizationFilter : Attribute, IAsyncActionFilter
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    private static readonly Regex XssPattern = new(
        @"<script[^>]*>.*?</script>|" +
        @"<iframe[^>]*>.*?</iframe>|" +
        @"<object[^>]*>.*?</object>|" +
        @"<embed[^>]*>.*?</embed>|" +
        @"javascript\s*:|" +
        @"data\s*:\s*text/html|" +
        @"vbscript\s*:|" +
        @"on\w+\s*=|" +
        @"expression\s*\(|" +
        @"@import\s+|" +
        @"<svg[^>]*>.*?</svg>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Singleline,
        RegexTimeout);

    private static readonly Regex StripHtmlTags = new(
        @"<[^>]*>",
        RegexOptions.Compiled,
        RegexTimeout);

    /// <summary>Soft mode preserves basic HTML tags but removes dangerous constructs.</summary>
    public bool SoftMode { get; init; }

    /// <summary>When true, encodes HTML entities instead of stripping tags.</summary>
    public bool EncodeInsteadOfStrip { get; init; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        // Skip sanitization for endpoints marked with [SkipSanitization]
        if (context.ActionDescriptor.EndpointMetadata.Any(m => m is SkipSanitizationAttribute))
        {
            await next();
            return;
        }

        // Skip sanitization for controllers marked with [SkipSanitization]
        var controllerType = context.Controller?.GetType();
        if (controllerType is not null &&
            controllerType.GetCustomAttributes(typeof(SkipSanitizationAttribute), inherit: true).Length > 0)
        {
            await next();
            return;
        }

        // Sanitize all string properties on action arguments
        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null)
                continue;

            SanitizeObject(argument);
        }

        await next();
    }

    private void SanitizeObject(object obj)
    {
        if (obj is null)
            return;

        var type = obj.GetType();

        if (!type.IsClass || type == typeof(string) || type.IsPrimitive || type.IsValueType)
            return;

        foreach (var prop in type.GetProperties())
        {
            if (prop.PropertyType != typeof(string) || !prop.CanRead || !prop.CanWrite)
                continue;

            var value = (string?)prop.GetValue(obj);
            if (string.IsNullOrEmpty(value))
                continue;

            var sanitized = EncodeInsteadOfStrip
                ? HtmlEncoder.Default.Encode(value)
                : SanitizeString(value, SoftMode);

            if (sanitized != value)
            {
                prop.SetValue(obj, sanitized);
            }
        }
    }

    private static string SanitizeString(string input, bool softMode)
    {
        // Remove XSS patterns first
        var result = XssPattern.Replace(input, string.Empty);

        if (!softMode)
        {
            // Remove remaining HTML tags
            result = StripHtmlTags.Replace(result, string.Empty);
        }

        return result.Trim();
    }
}
