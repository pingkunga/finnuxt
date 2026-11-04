namespace PortfolioTracker.Application.Common;

public static class GoldWeight
{
    // 1 baht-weight of 96.5% gold bar, in grams.
    public const decimal GramsPerBaht = 15.244m;

    public static decimal GramsFor(decimal amountPaid, decimal pricePerBaht) =>
        Math.Round(amountPaid / pricePerBaht * GramsPerBaht, 4, MidpointRounding.AwayFromZero);
}
