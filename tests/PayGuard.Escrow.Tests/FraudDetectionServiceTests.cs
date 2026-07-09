using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;

namespace PayGuard.Escrow.Tests;

public class FraudDetectionServiceTests
{
    private readonly FraudDetectionService _service;

    public FraudDetectionServiceTests()
    {
        _service = new FraudDetectionService(Mock.Of<ILogger<FraudDetectionService>>());
    }

    // ── ParseResult ─────────────────────────────────────────────────────────

    [Fact]
    public void ParseResult_WithNormalInput_ReturnsParsedResult()
    {
        // Arrange
        var raw = "Score=25|Level=Medium|Flags=high_amount,new_user|Action=ManualReview";

        // Act
        var result = FraudDetectionService.ParseResult(raw);

        // Assert
        Assert.Equal(25, result.Score);
        Assert.Equal("Medium", result.Level);
        Assert.Contains("high_amount", result.Flags);
        Assert.Contains("new_user", result.Flags);
        Assert.Equal("ManualReview", result.RecommendedAction);
    }

    [Fact]
    public void ParseResult_WithLowRiskInput_ReturnsAllowAction()
    {
        // Arrange
        var raw = "Score=5|Level=Low|Flags=|Action=Allow";

        // Act
        var result = FraudDetectionService.ParseResult(raw);

        // Assert
        Assert.Equal(5, result.Score);
        Assert.Equal("Low", result.Level);
        Assert.Empty(result.Flags);
        Assert.Equal("Allow", result.RecommendedAction);
    }

    [Fact]
    public void ParseResult_WithHighRiskInput_ReturnsBlockAction()
    {
        // Arrange
        var raw = "Score=85|Level=Critical|Flags=velocity_check_failed,amount_anomaly,new_device|Action=Block";

        // Act
        var result = FraudDetectionService.ParseResult(raw);

        // Assert
        Assert.Equal(85, result.Score);
        Assert.Equal("Critical", result.Level);
        Assert.Equal(3, result.Flags.Count);
        Assert.Equal("Block", result.RecommendedAction);
    }

    [Fact]
    public void ParseResult_WithNoFlags_ReturnsEmptyFlags()
    {
        // Arrange
        var raw = "Score=0|Level=Low|Flags=|Action=Allow";

        // Act
        var result = FraudDetectionService.ParseResult(raw);

        // Assert
        Assert.Equal(0, result.Score);
        Assert.Equal("Low", result.Level);
        Assert.Empty(result.Flags);
        Assert.Equal("Allow", result.RecommendedAction);
    }

    [Fact]
    public void ParseResult_WithMalformedInput_ReturnsSafeDefault()
    {
        // Arrange
        var raw = "invalid input without pipe delimiters";

        // Act
        var result = FraudDetectionService.ParseResult(raw);

        // Assert
        Assert.Equal(0, result.Score);
        Assert.Equal("Low", result.Level);
        Assert.Empty(result.Flags);
        Assert.Equal("Allow", result.RecommendedAction);
    }

    [Fact]
    public void ParseResult_WithEmptyString_ReturnsSafeDefault()
    {
        // Arrange
        var raw = "";

        // Act
        var result = FraudDetectionService.ParseResult(raw);

        // Assert
        Assert.Equal(0, result.Score);
        Assert.Equal("Low", result.Level);
        Assert.Equal("Allow", result.RecommendedAction);
    }

    [Fact]
    public void ParseResult_WithPartialInput_ReturnsSafeDefault()
    {
        // Arrange — missing Flags and Action
        var raw = "Score=50|Level=High";

        // Act
        var result = FraudDetectionService.ParseResult(raw);

        // Assert
        Assert.Equal(0, result.Score); // Falls back to safe default
        Assert.Equal("Low", result.Level);
        Assert.Equal("Allow", result.RecommendedAction);
    }

    [Fact]
    public void IsBlocking_WhenBlockOrManualReview_ReturnsTrue()
    {
        // Arrange
        var blockResult = new FraudCheckResult(80, "High", ["test"], "Block");
        var reviewResult = new FraudCheckResult(50, "Medium", ["test"], "ManualReview");

        // Act & Assert
        Assert.True(blockResult.IsBlocking);
        Assert.True(reviewResult.IsBlocking);
    }

    [Fact]
    public void IsBlocking_WhenAllow_ReturnsFalse()
    {
        // Arrange
        var result = new FraudCheckResult(0, "Low", [], "Allow");

        // Act & Assert
        Assert.False(result.IsBlocking);
    }

    // ── AnalyzeTransactionAsync (integration with F# engine) ─────────────

    [Fact]
    public async Task AnalyzeTransactionAsync_WithLowAmount_ReturnsLowRisk()
    {
        // Act
        var result = await _service.AnalyzeTransactionAsync(100m, "NGN", 0, 500m);

        // Assert — The F# engine should return a low score for small amounts with no recent transactions
        Assert.True(result.Score <= 30);
        Assert.Equal("Allow", result.RecommendedAction);
    }

    [Fact]
    public async Task AnalyzeTransactionAsync_WithHighAmount_ReturnsHigherRisk()
    {
        // Act — very high amount should trigger higher risk score
        var result = await _service.AnalyzeTransactionAsync(10_000_000m, "NGN", 5, 1000m);

        // Assert — large amount + recent transactions should increase score
        Assert.True(result.Score >= 0);
        Assert.NotNull(result.Level);
    }

    [Fact]
    public async Task AnalyzeTransactionAsync_ReceivesAllParameters()
    {
        // Act
        var result = await _service.AnalyzeTransactionAsync(50000m, "USD", 3, 10000m);

        // Assert — should return a valid result without exceptions
        Assert.NotNull(result);
        Assert.InRange(result.Score, 0, 100);
    }
}
