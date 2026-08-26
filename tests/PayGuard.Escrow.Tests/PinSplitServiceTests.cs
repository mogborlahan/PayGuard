using PayGuard.Escrow.Services;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Regression tests for the 12-digit IVR delivery code split (6+6):
/// the seller's handoff call announces the FIRST 6 digits (seller enters them in
/// the app to confirm dispatch) and the buyer's arrival call announces the LAST
/// 6 digits (buyer enters them in the app to confirm delivery). Both halves must
/// always be exactly 6 digits, concatenate to a 12-digit full code, and the
/// stored hash must cover the full 12-digit code — never a single half.
/// </summary>
public class PinSplitServiceTests
{
    private readonly PinSplitService _service = new();

    [Fact]
    public void GenerateCode_ReturnsSixDigitSellerAndBuyerHalves()
    {
        var split = _service.GenerateCode();

        Assert.Equal(6, split.SellerPin.Length);
        Assert.Equal(6, split.BuyerPin.Length);
        Assert.Equal(12, (split.SellerPin + split.BuyerPin).Length);
    }

    [Fact]
    public void GenerateCode_HalvesAreNumericOnly()
    {
        for (var i = 0; i < 50; i++)
        {
            var split = _service.GenerateCode();

            Assert.Matches("^[0-9]{6}$", split.SellerPin);
            Assert.Matches("^[0-9]{6}$", split.BuyerPin);
        }
    }

    [Fact]
    public void GenerateCode_HashesTheFullTwelveDigitCode()
    {
        var split = _service.GenerateCode();

        // The hash must cover the full 12-digit code (seller half || buyer half),
        // so neither half can be verified or derived on its own.
        var fullCode = split.SellerPin + split.BuyerPin;
        Assert.Equal(PinSplitService.HashCode(fullCode), split.FullCodeHash);
        Assert.Equal(64, split.FullCodeHash.Length); // SHA-256 hex
    }

    [Fact]
    public void GenerateCode_ProducesVaryingCodes()
    {
        var seen = new HashSet<string>();
        for (var i = 0; i < 200; i++)
        {
            var split = _service.GenerateCode();
            seen.Add(split.SellerPin + split.BuyerPin);
        }

        Assert.True(seen.Count > 1, "Random generator should produce varied 12-digit codes.");
    }

    [Fact]
    public void HashCode_IsStableSha256HexAndSensitiveToInput()
    {
        var a = PinSplitService.HashCode("111111111111");
        var b = PinSplitService.HashCode("111111111111");
        var c = PinSplitService.HashCode("111112111111");

        Assert.Equal(a, b);
        Assert.Equal(64, a.Length);
        Assert.NotEqual(a, c);
    }
}
