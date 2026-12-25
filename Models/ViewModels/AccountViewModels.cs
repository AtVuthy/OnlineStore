using System.ComponentModel.DataAnnotations;
using OnlineStore.Helpers;

namespace OnlineStore.Models.ViewModels;

public class RegisterViewModel
{
    [MustBeTrue(ErrorMessage = "Please agree to the Terms of Use and the Privacy Policy.")]
    public bool AcceptTerms { get; set; }

    [StringLength(50), Display(Name = "Province / City")]
    public string? Province { get; set; }

    [Required, StringLength(100), Display(Name = "Full Name")]
    public string FullName { get; set; } = "";

    [Required, EmailAddress]
    public string Email { get; set; } = "";

    [Phone, Display(Name = "Phone Number")]
    public string? PhoneNumber { get; set; }

    /// <summary>buyer, seller or driver.</summary>
    [Display(Name = "I want to")]
    public string AccountType { get; set; } = "buyer";

    public bool RegisterAsSeller { get => AccountType == "seller"; set { if (value) AccountType = "seller"; } }
    public bool RegisterAsDriver => AccountType == "driver";

    // Delivery driver
    [Display(Name = "Vehicle")]
    public VehicleType? VehicleType { get; set; }

    [StringLength(20), Display(Name = "Plate number")]
    public string? VehiclePlate { get; set; }

    [Display(Name = "Provinces you deliver in")]
    public List<string>? DriverProvinces { get; set; }

    [Display(Name = "ID card or driving licence (photo)")]
    public IFormFile? DriverDocument { get; set; }

    [StringLength(100), RegularExpression(@"^[^<>]*$", ErrorMessage = "A store name cannot contain < or >."), Display(Name = "Store Name")]
    public string? StoreName { get; set; }

    [StringLength(1000), Display(Name = "What do you sell?")]
    public string? StoreDescription { get; set; }

    [Required, StringLength(100, MinimumLength = 8), DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [DataType(DataType.Password), Display(Name = "Confirm Password")]
    [Compare(nameof(Password), ErrorMessage = "The passwords do not match.")]
    public string ConfirmPassword { get; set; } = "";
}

public class LoginViewModel
{
    /// <summary>The e-mail address, or the phone number the account logs in with.</summary>
    [Required, StringLength(256), Display(Name = "Email or phone")]
    public string Email { get; set; } = "";

    [Required, DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [Display(Name = "Remember me")]
    public bool RememberMe { get; set; }
}

public class ProfileViewModel
{
    [Required, StringLength(100), Display(Name = "Full Name")]
    public string FullName { get; set; } = "";

    public string Email { get; set; } = "";

    [Phone, Display(Name = "Phone Number")]
    public string? PhoneNumber { get; set; }

    [StringLength(300), Display(Name = "Default Shipping Address")]
    public string? Address { get; set; }

    [StringLength(50), Display(Name = "Province / City")]
    public string? Province { get; set; }

    public bool IsSeller { get; set; }

    public bool IsBuyer { get; set; }

    /// <summary>Buyer: send me an e-mail when I leave items in my cart.</summary>
    [Display(Name = "E-mail me when I leave items in my cart")]
    public bool CartReminders { get; set; } = true;

    /// <summary>Buyer: send me an e-mail when something in my wishlist gets cheaper.</summary>
    [Display(Name = "E-mail me when a product in my wishlist gets cheaper")]
    public bool PriceAlerts { get; set; } = true;

    [StringLength(100), RegularExpression(@"^[^<>]*$", ErrorMessage = "A store name cannot contain < or >."), Display(Name = "Store Name")]
    public string? StoreName { get; set; }

    [StringLength(1000), Display(Name = "Store Description")]
    public string? StoreDescription { get; set; }
}

public class ForgotPasswordViewModel
{
    [Required, EmailAddress]
    public string Email { get; set; } = "";
}

public class ResetPasswordViewModel
{
    [Required, EmailAddress]
    public string Email { get; set; } = "";

    [Required]
    public string Token { get; set; } = "";

    [Required, StringLength(100, MinimumLength = 8), DataType(DataType.Password), Display(Name = "New password")]
    public string Password { get; set; } = "";

    [DataType(DataType.Password), Display(Name = "Confirm Password")]
    [Compare(nameof(Password), ErrorMessage = "The passwords do not match.")]
    public string ConfirmPassword { get; set; } = "";
}

/// <summary>Last step of a first login with Google or Facebook: the e-mail comes from them, the rest from this form.</summary>
public class ExternalRegisterViewModel
{
    [MustBeTrue(ErrorMessage = "Please agree to the Terms of Use and the Privacy Policy.")]
    public bool AcceptTerms { get; set; }

    public string Email { get; set; } = "";

    [Required, StringLength(100), Display(Name = "Full Name")]
    public string FullName { get; set; } = "";

    [Phone, Display(Name = "Phone Number")]
    public string? PhoneNumber { get; set; }

    [StringLength(50), Display(Name = "Province / City")]
    public string? Province { get; set; }

    /// <summary>buyer or seller (drivers register with the full form: they upload an ID).</summary>
    [Display(Name = "I want to")]
    public string AccountType { get; set; } = "buyer";

    [StringLength(100), RegularExpression(@"^[^<>]*$", ErrorMessage = "A store name cannot contain < or >."), Display(Name = "Store Name")]
    public string? StoreName { get; set; }

    [StringLength(1000), Display(Name = "What do you sell?")]
    public string? StoreDescription { get; set; }
}

public class TwoFactorSetupViewModel
{
    public string SharedKey { get; set; } = "";
    public string QrCode { get; set; } = "";

    [Required, StringLength(7, MinimumLength = 6), Display(Name = "6-digit code")]
    public string Code { get; set; } = "";
}

public class TwoFactorLoginViewModel
{
    [Required, StringLength(7, MinimumLength = 6), Display(Name = "6-digit code")]
    public string Code { get; set; } = "";

    [Display(Name = "Don't ask again on this device")]
    public bool RememberDevice { get; set; }

    public bool RememberMe { get; set; }
}

public class RecoveryCodeLoginViewModel
{
    [Required, StringLength(20), Display(Name = "Recovery code")]
    public string Code { get; set; } = "";
}
