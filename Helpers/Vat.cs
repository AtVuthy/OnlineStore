namespace OnlineStore.Helpers;

/// <summary>
/// VAT with prices that already include it: the VAT inside a price is price × rate / (100 + rate).
/// For example at 10%: $11.00 includes $1.00 of VAT.
/// </summary>
public static class Vat
{
    public const decimal MaxRate = 30m;

    public static decimal Included(decimal grossAmount, decimal ratePercent) =>
        grossAmount <= 0 || ratePercent <= 0 ? 0 : Math.Round(grossAmount * ratePercent / (100m + ratePercent), 2, MidpointRounding.AwayFromZero);
}
