using System.ComponentModel.DataAnnotations;

namespace PayGuard.Web.Validation;

/// <summary>
/// Validates that a <see cref="Guid"/> value is not empty (not <see cref="Guid.Empty"/>).
/// Use this instead of <see cref="RequiredAttribute"/> on non-nullable <c>Guid</c> properties,
/// since <c>[Required]</c> ignores non-nullable value types in ASP.NET Core model binding.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter, AllowMultiple = false)]
public sealed class NotEmptyGuidAttribute : ValidationAttribute
{
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is Guid guid && guid == Guid.Empty)
        {
            var msg = string.IsNullOrEmpty(ErrorMessage)
                ? $"{validationContext.DisplayName} must not be empty."
                : FormatErrorMessage(validationContext.DisplayName);
            return new ValidationResult(msg);
        }

        return ValidationResult.Success;
    }
}
