namespace OnlineStore.Helpers;

public enum PreOrderProblem { None, DateMissing, DateNotInFuture, DateTooFar, NoQuota }

/// <summary>
/// Pre-orders: a seller sells a product before it is in stock. The product's <b>stock is the number of pre-orders the seller will accept</b>
/// (so every existing stock check keeps working), buyers pay in full when they order, and the seller cannot ship before the release date.
/// </summary>
public static class PreOrders
{
    /// <summary>How far ahead a release date may be.</summary>
    public const int MaxDaysAhead = 180;

    /// <summary>"Today" the way the rest of the shop counts it (server time, as for sales and store holidays).</summary>
    public static DateOnly Today() => DateOnly.FromDateTime(DateTime.Now);

    public static PreOrderProblem Check(bool isPreOrder, DateOnly? releaseDate, int quota, DateOnly today)
    {
        if (!isPreOrder) return PreOrderProblem.None;
        if (releaseDate is null) return PreOrderProblem.DateMissing;
        if (releaseDate <= today) return PreOrderProblem.DateNotInFuture;
        if (releaseDate > today.AddDays(MaxDaysAhead)) return PreOrderProblem.DateTooFar;
        return quota < 1 ? PreOrderProblem.NoQuota : PreOrderProblem.None;
    }
}
