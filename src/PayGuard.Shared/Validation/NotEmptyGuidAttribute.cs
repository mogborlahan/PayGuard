using System.ComponentModel.DataAnnotations;

namespace PayGuard.Shared.Validation;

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
