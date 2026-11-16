using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Moq;
using PayGuard.Shared.Infrastructure;

namespace PayGuard.Identity.Tests;

public class NinHashingServiceTests
{
    private static NinHashingService CreateService(string? secret = "test-nin-hmac-secret-that-is-long-enough")
    {
        var configuration = new Mock<IConfiguration>();
        configuration.Setup(c => c[NinHashingService.ConfigKey]).Returns(secret);
        return new NinHashingService(configuration.Object);
    }

    [Fact]
    public void Hash_IsDeterministic_ForEquivalentFormatting()
    {
        var service = CreateService();

        var plain = service.Hash("12345678901");
        var dashed = service.Hash("123-456-789-01");
        var spaced = service.Hash("  123 456 789 01  ");

        Assert.Equal(64, plain.Length);
        Assert.Equal(plain, dashed);
        Assert.Equal(plain, spaced);
    }

    [Fact]
    public void Hash_IsKeyed_NotPlainSha256()
    {
        var service = CreateService();
        var plainSha256 = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes("12345678901")));

        Assert.NotEqual(plainSha256, service.Hash("12345678901"));
    }

    [Fact]
    public void Hash_Throws_WhenSecretIsMissing()
    {
        var service = CreateService(secret: null);

        Assert.False(service.IsConfigured);
        Assert.Throws<InvalidOperationException>(() => service.Hash("12345678901"));
    }

    [Fact]
    public void IsConfigured_IsFalse_WhenSecretIsTooShort()
    {
        var service = CreateService(secret: "too-short");

        Assert.False(service.IsConfigured);
        Assert.Throws<InvalidOperationException>(() => service.Hash("12345678901"));
    }

    [Theory]
    [InlineData("1234567890")]
    [InlineData("123456789012")]
    [InlineData("abcdefghijk")]
    [InlineData("1234567890a")]
    [InlineData("123-456-789-0O")]
    public void Normalize_RejectsInvalidNin(string nin)
    {
        Assert.Throws<ArgumentException>(() => NinHashingService.Normalize(nin));
    }
}
