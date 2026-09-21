using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PayGuard.Shared.DTOs;

namespace PayGuard.Identity.Tests;

/// <summary>
/// The password minimum lives in two places — IdentityOptions.Password.RequiredLength, which
/// actually enforces it, and a StringLength attribute on each request DTO, which is what a
/// client sees. They had drifted (12 vs 8), and nothing noticed: the DTO happily accepted an
/// 8-character password that the server then refused. This reads the configured policy and
/// compares it to the attributes, so the next drift fails the build instead of a signup.
/// </summary>
public class PasswordPolicyAlignmentTests
{
    private static int ConfiguredRequiredLength()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "Host=localhost;Database=policeshape;Username=x;Password=x",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdentityModule(configuration);

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<IdentityOptions>>().Value.Password.RequiredLength;
    }

    /// <summary>
    /// Reads the declared minimum. These DTOs are records, so the attribute sits on the
    /// constructor parameter rather than the generated property (see
    /// <c>AuthRequestValidationTests</c> for the detail), and that is also what ASP.NET Core
    /// validates them through.
    /// </summary>
    private static int? DtoMinimumLength<T>(string parameterName)
    {
        var parameter = typeof(T).GetConstructors().Single()
            .GetParameters()
            .FirstOrDefault(p => p.Name == parameterName);
        Assert.NotNull(parameter);
        return parameter!.GetCustomAttribute<StringLengthAttribute>()?.MinimumLength;
    }

    [Fact]
    public void ConfiguredPolicy_RequiresTwelveCharacters()
    {
        // Guards the assertion below: if the policy is ever relaxed, this test says so explicitly
        // rather than silently agreeing with a lower DTO bound.
        Assert.Equal(12, ConfiguredRequiredLength());
    }

    [Fact]
    public void EveryPasswordBearingRequestDto_MinimumMatchesTheConfiguredPolicy()
    {
        var required = ConfiguredRequiredLength();

        var minimums = new Dictionary<string, int?>
        {
            ["SetupCredentialsRequest.Password"] = DtoMinimumLength<SetupCredentialsRequest>("Password"),
            ["ResetPasswordRequest.NewPassword"] = DtoMinimumLength<ResetPasswordRequest>("NewPassword"),
            ["ChangePasswordRequest.NewPassword"] = DtoMinimumLength<ChangePasswordRequest>("NewPassword"),
        };

        foreach (var (name, minimum) in minimums)
        {
            Assert.True(
                minimum == required,
                $"{name} allows {minimum?.ToString() ?? "no minimum"} but Identity requires {required}. " +
                "A lower bound lets a client accept a password the server will reject.");
        }
    }
}
