using PayGuard.Shared.Enums;
using PayGuard.Shared.ValueObjects;

namespace PayGuard.Shared.Tests;

public class MoneyTests
{
    [Fact]
    public void Add_WhenCurrencyMatches_ReturnsCombinedAmount()
    {
        var total = new Money(100m, "ngn").Add(new Money(50m, "NGN"));

        Assert.Equal(150m, total.Amount);
        Assert.Equal("NGN", total.Currency);
    }

    [Fact]
    public void Add_WhenCurrencyDiffers_Throws()
    {
        var left = new Money(100m, "NGN");
        var right = new Money(50m, "USD");

        Assert.Throws<InvalidOperationException>(() => left.Add(right));
    }

    [Fact]
    public void Subtract_WhenCurrencyMatches_ReturnsDifference()
    {
        var total = new Money(100m, "NGN").Subtract(new Money(40m, "NGN"));

        Assert.Equal(60m, total.Amount);
        Assert.Equal("NGN", total.Currency);
    }

    [Fact]
    public void Constructor_RejectsNegativeAmount()
    {
        Assert.Throws<ArgumentException>(() => new Money(-1m, "NGN"));
    }
}

public class EmailTests
{
    [Theory]
    [InlineData("buyer@example.com")]
    [InlineData("admin.payguard@test.ng")]
    public void Create_WhenValidEmail_ReturnsNormalizedValue(string email)
    {
        var result = Email.Create(email);

        Assert.Equal(email.ToLowerInvariant(), result.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("space @example.com")]
    public void Create_WhenInvalidEmail_Throws(string email)
    {
        Assert.Throws<ArgumentException>(() => Email.Create(email));
    }
}

public class PhoneNumberTests
{
    [Theory]
    [InlineData("+2348012345678")]
    [InlineData("08012345678")]
    [InlineData("080 123 4567")]
    public void Create_WhenValidPhoneNumber_ReturnsValue(string phoneNumber)
    {
        var result = PhoneNumber.Create(phoneNumber);

        Assert.Equal(phoneNumber, result.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("abcdefghijklmnopqrstuvwxyz")]
    public void Create_WhenInvalidPhoneNumber_Throws(string phoneNumber)
    {
        Assert.Throws<ArgumentException>(() => PhoneNumber.Create(phoneNumber));
    }
}

public class EnumTests
{
    [Fact]
    public void TransactionStatus_IncludesEscrowLifecycleValues()
    {
        Assert.Equal(TransactionStatus.Created, Enum.Parse<TransactionStatus>("Created"));
        Assert.Equal(TransactionStatus.Funded, Enum.Parse<TransactionStatus>("Funded"));
        Assert.Equal(TransactionStatus.Released, Enum.Parse<TransactionStatus>("Released"));
        Assert.Equal(TransactionStatus.Refunded, Enum.Parse<TransactionStatus>("Refunded"));
        Assert.Equal(TransactionStatus.Cancelled, Enum.Parse<TransactionStatus>("Cancelled"));
    }

    [Fact]
    public void UserRole_IncludesAdminBuyerSeller()
    {
        Assert.Equal(UserRole.Buyer, Enum.Parse<UserRole>("Buyer"));
        Assert.Equal(UserRole.Seller, Enum.Parse<UserRole>("Seller"));
        Assert.Equal(UserRole.Admin, Enum.Parse<UserRole>("Admin"));
    }
}
