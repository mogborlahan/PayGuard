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
    public void Subtract_WhenCurrencyDiffers_Throws()
    {
        var left = new Money(100m, "NGN");
        var right = new Money(40m, "USD");

        Assert.Throws<InvalidOperationException>(() => left.Subtract(right));
    }

    [Fact]
    public void Subtract_ResultCannotBeNegative_Throws()
    {
        // Money constructor rejects negative amounts, so subtracting a larger
        // amount from a smaller one throws in the result construction.
        Assert.Throws<ArgumentException>(() =>
            new Money(40m, "NGN").Subtract(new Money(100m, "NGN")));
    }

    [Fact]
    public void Constructor_RejectsNegativeAmount()
    {
        Assert.Throws<ArgumentException>(() => new Money(-1m, "NGN"));
    }

    [Fact]
    public void Constructor_RejectsEmptyCurrency()
    {
        Assert.Throws<ArgumentException>(() => new Money(100m, ""));
    }

    [Fact]
    public void Constructor_RejectsNullCurrency()
    {
        Assert.Throws<ArgumentException>(() => new Money(100m, null!));
    }

    [Fact]
    public void Constructor_NormalizesCurrencyToUpper()
    {
        var money = new Money(100m, "ngn");

        Assert.Equal("NGN", money.Currency);
    }

    [Fact]
    public void ToString_ReturnsFormattedString()
    {
        var money = new Money(1500m, "NGN");

        Assert.Equal("NGN 1500.00", money.ToString());
    }

    [Fact]
    public void Equality_SameAmountAndCurrency_AreEqual()
    {
        var a = new Money(100m, "NGN");
        var b = new Money(100m, "NGN");

        Assert.Equal(a, b);
        Assert.True(a == b);
    }

    [Fact]
    public void Equality_DifferentCurrency_AreNotEqual()
    {
        var a = new Money(100m, "NGN");
        var b = new Money(100m, "USD");

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Add_WithZeroAmount_ReturnsSame()
    {
        var original = new Money(100m, "NGN");
        var result = original.Add(new Money(0m, "NGN"));

        Assert.Equal(100m, result.Amount);
        Assert.Equal("NGN", result.Currency);
    }

    [Fact]
    public void Add_DoesNotMutateOriginal()
    {
        var original = new Money(100m, "NGN");
        original.Add(new Money(50m, "NGN"));

        Assert.Equal(100m, original.Amount); // original unchanged
    }
}

public class EmailTests
{
    [Theory]
    [InlineData("buyer@example.com")]
    [InlineData("admin.payguard@test.ng")]
    [InlineData("user+tag@domain.co.uk")]
    public void Create_WhenValidEmail_ReturnsNormalizedValue(string email)
    {
        var result = Email.Create(email);

        Assert.Equal(email.ToLowerInvariant(), result.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("not-an-email")]
    [InlineData("@domain.com")]
    [InlineData("user@")]
    [InlineData("space @example.com")]
    public void Create_WhenInvalidEmail_Throws(string email)
    {
        Assert.Throws<ArgumentException>(() => Email.Create(email));
    }

    [Fact]
    public void Create_NullEmail_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentException>(() => Email.Create(null!));
    }

    [Fact]
    public void Create_TrimsAndNormalizes()
    {
        var result = Email.Create("  User@Example.COM  ");

        Assert.Equal("user@example.com", result.Value);
    }

    [Fact]
    public void ToString_ReturnsValue()
    {
        var email = Email.Create("test@example.com");

        Assert.Equal("test@example.com", email.ToString());
    }

    [Fact]
    public void Equality_SameEmail_AreEqual()
    {
        var a = Email.Create("user@example.com");
        var b = Email.Create("user@example.com");

        Assert.Equal(a, b);
        Assert.True(a == b);
    }

    [Fact]
    public void Equality_DifferentEmail_AreNotEqual()
    {
        var a = Email.Create("user1@example.com");
        var b = Email.Create("user2@example.com");

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Create_WithUppercase_NormalizesToLower()
    {
        var result = Email.Create("USER@EXAMPLE.COM");

        Assert.Equal("user@example.com", result.Value);
    }
}

public class PhoneNumberTests
{
    [Theory]
    [InlineData("+2348012345678")]
    [InlineData("08012345678")]
    [InlineData("080 123 4567")]
    [InlineData("+1-555-123-4567")]
    public void Create_WhenValidPhoneNumber_ReturnsValue(string phoneNumber)
    {
        var result = PhoneNumber.Create(phoneNumber);

        Assert.Equal(phoneNumber, result.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("123")]
    [InlineData("abcdefghijklmnopqrstuvwxyz")]
    [InlineData("12")]
    public void Create_WhenInvalidPhoneNumber_Throws(string phoneNumber)
    {
        Assert.Throws<ArgumentException>(() => PhoneNumber.Create(phoneNumber));
    }

    [Fact]
    public void Create_NullPhoneNumber_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentException>(() => PhoneNumber.Create(null!));
    }

    [Fact]
    public void Create_TrimsWhitespace()
    {
        var result = PhoneNumber.Create("  +2348012345678  ");

        Assert.Equal("+2348012345678", result.Value);
    }

    [Fact]
    public void ToString_ReturnsValue()
    {
        var phone = PhoneNumber.Create("+2348012345678");

        Assert.Equal("+2348012345678", phone.ToString());
    }

    [Fact]
    public void Equality_SameNumber_AreEqual()
    {
        var a = PhoneNumber.Create("+2348012345678");
        var b = PhoneNumber.Create("+2348012345678");

        Assert.Equal(a, b);
        Assert.True(a == b);
    }

    [Fact]
    public void Equality_DifferentNumber_AreNotEqual()
    {
        var a = PhoneNumber.Create("+2348012345678");
        var b = PhoneNumber.Create("+2348098765432");

        Assert.NotEqual(a, b);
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
