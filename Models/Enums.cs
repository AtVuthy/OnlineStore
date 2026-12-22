using System.ComponentModel.DataAnnotations;

namespace OnlineStore.Models;

public enum OrderStatus
{
    Pending,
    Processing,
    Shipped,
    Delivered,
    Cancelled
}

/// <summary>Fulfilment status of one order line, managed by the seller who owns the product.</summary>
public enum FulfilmentStatus
{
    Pending,
    Shipped,
    Delivered,
    Cancelled
}

public enum PaymentMethod
{
    [Display(Name = "Cash on Delivery")] CashOnDelivery,
    [Display(Name = "Bank Transfer")] BankTransfer,
    [Display(Name = "Credit / Debit Card")] Card,
    [Display(Name = "KHQR")] Khqr,
    /// <summary>An order that a gift card paid in full (never chosen by the buyer).</summary>
    [Display(Name = "Gift card")] GiftCard
}

/// <summary>One attempt to pay an order online (card or KHQR) through a payment gateway.</summary>
public enum TransactionStatus
{
    Pending,
    Approved,
    Declined,
    Expired
}

public enum RefundStatus
{
    /// <summary>Being sent to the gateway right now.</summary>
    [Display(Name = "Sending")] Sending,
    [Display(Name = "Sent")] Sent,
    /// <summary>The gateway said no, or the answer was unclear. Not tried again by itself.</summary>
    [Display(Name = "Failed")] Failed,
    /// <summary>A failed refund that an admin has dealt with (tried again, or sent the money by hand).</summary>
    [Display(Name = "Failed (handled)")] Dismissed
}

public enum CouponType
{
    [Display(Name = "Percentage")] Percent,
    [Display(Name = "Fixed amount")] Fixed
}

public enum PayoutStatus
{
    Requested,
    Paid,
    Rejected
}

public enum PaymentStatus
{
    Pending,
    Paid,
    Cancelled,
    Refunded
}

public enum SellerStatus
{
    [Display(Name = "Not a seller")] None,
    [Display(Name = "Awaiting approval")] Pending,
    Approved,
    Suspended
}

public static class Roles
{
    public const string Admin = "Admin";
    public const string Seller = "Seller";
    public const string Buyer = "Buyer";
    public const string Driver = "Driver";
}

/// <summary>Marketplace check of a new product (Admin → Products to approve).</summary>
public enum ProductApproval
{
    [Display(Name = "Approved")] Approved,
    [Display(Name = "Waiting for approval")] Pending,
    [Display(Name = "Not approved")] Rejected
}

/// <summary>Delivery driver account (motorcycle, tuk-tuk…): drivers need admin approval before they can take jobs.</summary>
public enum DriverStatus
{
    [Display(Name = "Not a driver")] None,
    [Display(Name = "Awaiting approval")] Pending,
    Approved,
    Suspended
}

public enum VehicleType
{
    Motorcycle,
    [Display(Name = "Tuk-tuk / remorque")] Tuktuk,
    [Display(Name = "Car / van")] Car
}

/// <summary>A marketplace delivery: one seller's items of one order, carried by a driver.</summary>
public enum JobStatus
{
    [Display(Name = "Waiting for a driver")] Open,
    [Display(Name = "Driver going to the store")] Accepted,
    [Display(Name = "On the way to the buyer")] PickedUp,
    Delivered,
    Cancelled
}

/// <summary>Part of the day the buyer wants the delivery (shown to the seller and the driver).</summary>
public enum DeliverySlot
{
    [Display(Name = "Any time")] Any = 0,
    [Display(Name = "Morning (8:00–12:00)")] Morning = 1,
    [Display(Name = "Afternoon (12:00–17:00)")] Afternoon = 2,
    [Display(Name = "Evening (17:00–20:00)")] Evening = 3
}

public enum ReportReason
{
    [Display(Name = "Fake or copied product")] Fake = 1,
    [Display(Name = "Wrong description or photos")] WrongInfo = 2,
    [Display(Name = "Not allowed to be sold")] Prohibited = 3,
    [Display(Name = "Offensive content")] Offensive = 4,
    [Display(Name = "Other problem")] Other = 5
}

public enum ReportStatus
{
    [Display(Name = "Open")] Open = 0,
    [Display(Name = "Dismissed")] Dismissed = 1,
    [Display(Name = "Product hidden")] Hidden = 2
}

/// <summary>Parts of the admin area a staff member may use. Full admins (no areas set) may use everything.</summary>
[Flags]
public enum StaffArea
{
    [Display(Name = "Dashboard only")] None = 0,
    [Display(Name = "Support")] Support = 1,
    [Display(Name = "Finance")] Finance = 2,
    [Display(Name = "Catalogue")] Catalogue = 4
}

/// <summary>Authorization policy names for the admin area (see <c>StaffAuthorizationHandler</c>).</summary>
public static class StaffPolicies
{
    /// <summary>Any active team member (the dashboard).</summary>
    public const string AnyMember = "Staff.AnyMember";
    public const string FullAdmin = "Staff.FullAdmin";
    public const string Support = "Staff.Support";
    public const string Finance = "Staff.Finance";
    public const string Catalogue = "Staff.Catalogue";
    /// <summary>Support or Catalogue (reported products).</summary>
    public const string Moderation = "Staff.Moderation";
    /// <summary>Support or Finance (seller and driver pages).</summary>
    public const string People = "Staff.People";
}
