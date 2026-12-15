using System.Linq.Expressions;
using OnlineStore.Models;

namespace OnlineStore.Services;

public static class ProductQueries
{
    /// <summary>A product is shown to buyers when it is listed and its seller is approved.</summary>
    public static readonly Expression<Func<Product, bool>> IsVisible =
        p => p.IsActive && p.Approval == ProductApproval.Approved && p.Seller!.SellerStatus == SellerStatus.Approved;

    public static IQueryable<Product> Visible(this IQueryable<Product> query) => query.Where(IsVisible);
}
