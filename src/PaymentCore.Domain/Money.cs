namespace PaymentCore.Domain;

/// <summary>
/// An amount in the smallest unit of a currency (kuruş, cent). Money is never
/// stored or computed as a floating point number: 0.1 + 0.2 must be exactly 0.3.
/// </summary>
public readonly record struct Money
{
    public long MinorUnits { get; }
    public string Currency { get; }

    private Money(long minorUnits, string currency)
    {
        MinorUnits = minorUnits;
        Currency = currency;
    }

    /// <summary>Creates a strictly positive amount, the only kind a ledger line may carry.</summary>
    public static Money Positive(long minorUnits, string currency)
    {
        if (minorUnits <= 0)
        {
            throw new DomainException(ErrorCodes.InvalidAmount, "Amount must be greater than zero.");
        }

        return new Money(minorUnits, NormalizeCurrency(currency));
    }

    public static string NormalizeCurrency(string? currency)
    {
        if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetter))
        {
            throw new DomainException(ErrorCodes.InvalidCurrency, "Currency must be a three-letter ISO 4217 code.");
        }

        return currency.ToUpperInvariant();
    }

    public override string ToString() => $"{MinorUnits} {Currency} (minor units)";
}
