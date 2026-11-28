using PaymentCore.Domain;

namespace PaymentCore.UnitTests;

public class MoneyTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Rejects_non_positive_amounts(long minorUnits)
    {
        var ex = Assert.Throws<DomainException>(() => Money.Positive(minorUnits, "TRY"));
        Assert.Equal(ErrorCodes.InvalidAmount, ex.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("TL")]
    [InlineData("TRYY")]
    [InlineData("T1Y")]
    public void Rejects_malformed_currency_codes(string? currency)
    {
        var ex = Assert.Throws<DomainException>(() => Money.Positive(100, currency!));
        Assert.Equal(ErrorCodes.InvalidCurrency, ex.Code);
    }

    [Fact]
    public void Normalizes_currency_to_upper_case()
    {
        Assert.Equal("TRY", Money.Positive(100, "try").Currency);
    }
}
