using System.ComponentModel.DataAnnotations;

namespace OnlineStore.Models.ViewModels;

public class ProductFormViewModel
{
    public int? ProductId { get; set; }

    [Required, StringLength(160), Display(Name = "Product Name")]
    public string ProductName { get; set; } = "";

    [StringLength(2000)]
    public string? Description { get; set; }

    [Range(typeof(decimal), "0.01", "999999999"), Display(Name = "Price ($)")]
    public decimal Price { get; set; }

    [Range(typeof(decimal), "0.01", "999999999"), Display(Name = "Sale price ($)")]
    public decimal? SalePrice { get; set; }

    [DataType(DataType.Date), Display(Name = "Sale ends (last day)")]
    public DateOnly? SaleEndsOn { get; set; }

    [Range(0, 1_000_000)]
    public int Stock { get; set; }

    /// <summary>Pre-order: sell it before it is in stock. Stock is then the number of pre-orders accepted.</summary>
    public bool IsPreOrder { get; set; }
    [DataType(DataType.Date), Display(Name = "Expected on")]
    public DateOnly? PreOrderReleaseOn { get; set; }

    [Display(Name = "Category"), Range(1, int.MaxValue, ErrorMessage = "Please choose a category.")]
    public int CategoryId { get; set; }

    [Display(Name = "Listed for sale")]
    public bool IsActive { get; set; } = true;

    /// <summary>Photos already saved (filled by the controller, never bound from the form).</summary>
    [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever]
    public List<ProductImage> ExistingImages { get; set; } = [];

    [Display(Name = "Add photos")]
    public List<IFormFile>? NewImages { get; set; }

    /// <summary>Ids of saved photos the seller ticked for removal.</summary>
    public List<int>? RemoveImageIds { get; set; }

    /// <summary>Saved photo chosen as the cover (shown first everywhere).</summary>
    public int? CoverImageId { get; set; }

    public const int MaxPhotos = MarketplaceSetting.PhotoLimitMax;

    /// <summary>How many photos this store may attach (set by the admin; filled by the controller).</summary>
    [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever]
    public int PhotoLimit { get; set; } = MaxPhotos;

    /// <summary>Name shown above the options, e.g. "Size / Colour".</summary>
    [StringLength(60), Display(Name = "Options name")]
    public string? VariantLabel { get; set; }

    /// <summary>Options the buyer chooses from. Rows without a name are ignored.</summary>
    public List<VariantInput> Options { get; set; } = [];

    public const int MaxOptions = 60;
}

public class VariantInput
{
    public int? Id { get; set; }
    [StringLength(80)]
    public string? Name { get; set; }
    [Range(typeof(decimal), "0.01", "999999999")]
    public decimal? Price { get; set; }
    [Range(0, 1_000_000)]
    public int Stock { get; set; }
}

public class SellerDashboardViewModel
{
    public SellerStatus Status { get; set; }
    public string? StoreName { get; set; }
    public int ProductCount { get; set; }
    public int ListedCount { get; set; }
    public int PendingItems { get; set; }
    public int ShippedItems { get; set; }
    public decimal SalesThisMonth { get; set; }
    public decimal SalesTotal { get; set; }
    public List<Product> LowStock { get; set; } = [];
    public List<OrderItem> ToShip { get; set; } = [];
}

public class AdminDashboardViewModel
{
    public int Products { get; set; }
    public int Buyers { get; set; }
    public int Sellers { get; set; }
    public int SellersPending { get; set; }
    public int OrdersPending { get; set; }
    public int PaymentsToVerify { get; set; }
    public decimal SalesThisMonth { get; set; }
    public decimal SalesTotal { get; set; }
    public Dictionary<OrderStatus, int> OrdersByStatus { get; set; } = [];
    public decimal CommissionThisMonth { get; set; }
    public int PayoutsRequested { get; set; }
    public decimal PayoutsRequestedAmount { get; set; }
    public int RefundsDue { get; set; }
    public decimal RefundsDueAmount { get; set; }
    public decimal OnlinePaidToday { get; set; }
    public int Reviews { get; set; }
    public decimal AverageRating { get; set; }
    public int ActiveCoupons { get; set; }
    public List<(string Name, int Units, decimal Revenue)> TopProducts { get; set; } = [];
    public List<Order> RecentOrders { get; set; } = [];
}

public class UserListItem
{
    public string Id { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string? PhoneNumber { get; set; }
    /// <summary>Set for people who log in by SMS (accounts made with a phone number have no e-mail).</summary>
    public string? LoginPhone { get; set; }
    public string? StoreName { get; set; }
    public SellerStatus SellerStatus { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public int Count { get; set; }
    public decimal Amount { get; set; }
    public bool IsLocked { get; set; }
}

public class CouponFormViewModel
{
    public int? CouponId { get; set; }

    [Required, StringLength(30, MinimumLength = 3), RegularExpression("^[A-Za-z0-9_-]+$", ErrorMessage = "Use letters, digits, - or _ only."), Display(Name = "Code")]
    public string Code { get; set; } = "";

    [StringLength(200), Display(Name = "Description (shown to you only)")]
    public string? Description { get; set; }

    [Display(Name = "Discount type")]
    public CouponType Type { get; set; } = CouponType.Percent;

    [Range(typeof(decimal), "0.01", "100000"), Display(Name = "Value")]
    public decimal Value { get; set; } = 10;

    [Range(typeof(decimal), "0", "1000000"), Display(Name = "Minimum spend ($)")]
    public decimal MinSubtotal { get; set; }

    [Range(typeof(decimal), "0.01", "1000000"), Display(Name = "Maximum discount ($)")]
    public decimal? MaxDiscount { get; set; }

    [DataType(DataType.Date), Display(Name = "Valid from")]
    public DateOnly? StartDate { get; set; }

    [DataType(DataType.Date), Display(Name = "Valid until")]
    public DateOnly? EndDate { get; set; }

    [Range(1, 1_000_000), Display(Name = "Total uses allowed")]
    public int? UsageLimit { get; set; }

    [Range(1, 1000), Display(Name = "Uses per buyer")]
    public int PerBuyerLimit { get; set; } = 1;

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;
}

public record CouponRow(Coupon Coupon, int Uses);

public class DeliveryFeesViewModel
{
    [Range(typeof(decimal), "0", "1000"), Display(Name = "Default delivery fee ($)")]
    public decimal DefaultFee { get; set; } = 3m;

    [Range(typeof(decimal), "0.01", "1000000"), Display(Name = "Free delivery over ($)")]
    public decimal? FreeOver { get; set; }

    public List<DeliveryRowInput> Rows { get; set; } = [];

    /// <summary>Seller form only: the seller has no prices of their own yet (the marketplace prices apply).</summary>
    public bool UsingMarketplace { get; set; }
    public bool IsSeller { get; set; }
}

public class DeliveryRowInput
{
    public string Province { get; set; } = "";

    [Range(typeof(decimal), "0", "1000")]
    public decimal? Fee { get; set; }

    public bool NoDelivery { get; set; }
}
