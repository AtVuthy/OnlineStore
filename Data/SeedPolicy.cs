using Microsoft.Extensions.Configuration;

namespace OnlineStore.Data;

/// <summary>
/// What the "Seed" settings may do on a LIVE server. The developer defaults (admin password Admin@12345, demo shops and a demo buyer
/// with known passwords) exist only for development: on a live server a missing password must stop the site from starting,
/// never silently create an administrator that anyone on the internet can guess.
/// </summary>
public static class SeedPolicy
{
    /// <summary>The passwords of the development accounts: well known, so never allowed on a live server.</summary>
    public static readonly string[] KnownPasswords =
    [
        "Admin@12345", "Seller@12345", "Buyer@12345",                                   // the development accounts (also in appsettings.json)
        "Change-Me-Str0ng!", "Not-used-when-SampleData-is-false-1A"                      // the placeholders in deploy/appsettings.Production.example.json
    ];

    /// <summary>Demo shops, products and a demo buyer: on by default for development only; a live server must ask for them with "Seed:SampleData": true.</summary>
    public static bool SampleData(bool development, IConfiguration seed) => seed.GetValue("SampleData", development);

    private static bool Weak(string? password) => string.IsNullOrWhiteSpace(password) || KnownPasswords.Contains(password, StringComparer.Ordinal);

    /// <summary>Why the administrator account may not be created now (null = fine). Only matters while that account does not exist yet.</summary>
    public static string? AdminProblem(bool development, IConfiguration seed) =>
        development || !Weak(seed["AdminPassword"]) ? null
        : "Seed:AdminPassword is missing (or is the well-known development password). On a live server set your own strong password in appsettings.Production.json, for example \"Seed\": { \"AdminPassword\": \"...\", \"SampleData\": false }.";

    /// <summary>Why the demo accounts may not be created now (null = fine).</summary>
    public static string? SampleProblem(bool development, IConfiguration seed) =>
        development || (!Weak(seed["SellerPassword"]) && !Weak(seed["BuyerPassword"])) ? null
        : "Seed:SampleData is on but Seed:SellerPassword / Seed:BuyerPassword are missing (or are the well-known development passwords). Set strong passwords, or set \"SampleData\": false.";
}
