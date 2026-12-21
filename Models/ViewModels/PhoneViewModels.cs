using System.ComponentModel.DataAnnotations;

namespace OnlineStore.Models.ViewModels;

/// <summary>Log in with a phone number and the code sent to it by SMS.</summary>
public class PhoneLoginViewModel
{
    [Required, StringLength(30), Display(Name = "Phone number")]
    public string Phone { get; set; } = "";

    [StringLength(10), Display(Name = "Code from the SMS")]
    public string? Code { get; set; }

    [Display(Name = "Remember me")]
    public bool RememberMe { get; set; }

    /// <summary>True once a code was sent: the page then asks for it.</summary>
    public bool CodeSent { get; set; }
}

/// <summary>Create a buyer account with a phone number instead of an e-mail address.</summary>
public class PhoneRegisterViewModel
{
    /// <summary>Checked in the second step (the one that creates the account), not when the code is asked for.</summary>
    public bool AcceptTerms { get; set; }

    [Required, StringLength(30), Display(Name = "Phone number")]
    public string Phone { get; set; } = "";

    [StringLength(10), Display(Name = "Code from the SMS")]
    public string? Code { get; set; }

    [StringLength(100), Display(Name = "Full Name")]
    public string? FullName { get; set; }

    [Display(Name = "Province / City")]
    public string? Province { get; set; }

    [StringLength(100), DataType(DataType.Password)]
    public string? Password { get; set; }

    [DataType(DataType.Password), Display(Name = "Confirm Password"), Compare(nameof(Password), ErrorMessage = "The passwords do not match.")]
    public string? ConfirmPassword { get; set; }

    public bool CodeSent { get; set; }
}

/// <summary>My Profile → Log in with my phone.</summary>
public class PhoneManageViewModel
{
    /// <summary>The number used to log in now (null = none).</summary>
    public string? Current { get; set; }

    /// <summary>The account has no e-mail, so the phone can't be removed.</summary>
    public bool PhoneOnly { get; set; }

    [StringLength(30), Display(Name = "Phone number")]
    public string? Phone { get; set; }

    [StringLength(10), Display(Name = "Code from the SMS")]
    public string? Code { get; set; }

    public bool CodeSent { get; set; }
}
