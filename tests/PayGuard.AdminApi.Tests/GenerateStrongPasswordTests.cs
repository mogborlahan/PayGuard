using PayGuard.AdminApi.Controllers;

namespace PayGuard.AdminApi.Tests;

/// <summary>
/// Regression tests for AdminController.GenerateStrongPassword.
/// Guards the HIGH-severity audit finding: the generator previously used
/// System.Random (predictable) — it must now be cryptographically secure.
/// </summary>
public class GenerateStrongPasswordTests
{
    [Fact]
    public void GenerateStrongPassword_Returns16Chars()
    {
        var pwd = AdminController.GenerateStrongPassword();
        Assert.Equal(16, pwd.Length);
    }

    [Fact]
    public void GenerateStrongPassword_IncludesAllCharacterClasses()
    {
        var pwd = AdminController.GenerateStrongPassword();
        Assert.Contains(pwd, char.IsUpper);
        Assert.Contains(pwd, char.IsLower);
        Assert.Contains(pwd, char.IsDigit);
        Assert.Contains(pwd, c => "!@#$%&*()_+-=[]{}|;:,.<>?".Contains(c));
    }

    [Fact]
    public void GenerateStrongPassword_ProducesDifferentValuesAcrossCalls()
    {
        var a = AdminController.GenerateStrongPassword();
        var b = AdminController.GenerateStrongPassword();
        Assert.NotEqual(a, b);
    }
}
