using System.Text.RegularExpressions;

/// <summary>
/// Represents a validated phone number supporting international format
/// with 7-15 digit length validation. Records provide structural
/// equality out of the box.
/// </summary>
namespace PayGuard.Shared.ValueObjects;

public sealed partial record PhoneNumber
{
    public string Value { get; }

    private PhoneNumber(string value)
    {
        Value = value;
    }

    public static PhoneNumber Create(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Phone number cannot be empty", nameof(value));

        value = value.Trim();

        if (!PhoneRegex().IsMatch(value))
            throw new ArgumentException("Invalid phone number format", nameof(value));

        return new PhoneNumber(value);
    }

    public override string ToString() => Value;

    [GeneratedRegex(@"^\+?[\d\s\-\(\)]{7,15}$")]
    private static partial Regex PhoneRegex();
}
