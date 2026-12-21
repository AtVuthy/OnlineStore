using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;

namespace OnlineStore.Services;

/// <summary>The kinds of marketing e-mail with an unsubscribe link (order, payment and security e-mails never have one).</summary>
public enum UnsubscribeKind { CartReminders = 1, PriceAlerts = 2, StoreNews = 3 }

/// <summary>What an unsubscribe link switches off. <paramref name="StoreName"/> is only set for <see cref="UnsubscribeKind.StoreNews"/>.</summary>
public record UnsubscribeTarget(string UserId, UnsubscribeKind Kind, string? StoreId);

public record UnsubscribeResult(UnsubscribeKind Kind, string? StoreName);

public interface IUnsubscribeService
{
    /// <summary>A link token for one person and one kind of e-mail (for stores: the store). It cannot be forged or changed, and does not expire.</summary>
    string CreateToken(string userId, UnsubscribeKind kind, string? storeId = null);
    UnsubscribeTarget? Read(string? token);
    /// <summary>What the token would switch off (to ask "are you sure?"), or null when the token is not valid.</summary>
    Task<UnsubscribeResult?> DescribeAsync(string? token);
    /// <summary>Switches it off. Can be done again without harm. Null when the token is not valid.</summary>
    Task<UnsubscribeResult?> ApplyAsync(string? token);
}

public class UnsubscribeService(ApplicationDbContext db, IDataProtectionProvider protection) : IUnsubscribeService
{
    private readonly IDataProtector protector = protection.CreateProtector("OnlineStore.Unsubscribe.v1");

    public string CreateToken(string userId, UnsubscribeKind kind, string? storeId = null) =>
        protector.Protect($"{userId}|{(int)kind}|{storeId}");

    public UnsubscribeTarget? Read(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 600) return null;
        try
        {
            var parts = protector.Unprotect(token).Split('|');
            if (parts.Length != 3 || parts[0].Length == 0 || !int.TryParse(parts[1], out var k) || !Enum.IsDefined((UnsubscribeKind)k)) return null;
            var kind = (UnsubscribeKind)k;
            if (kind == UnsubscribeKind.StoreNews && parts[2].Length == 0) return null;
            return new UnsubscribeTarget(parts[0], kind, kind == UnsubscribeKind.StoreNews ? parts[2] : null);
        }
        catch (System.Security.Cryptography.CryptographicException) { return null; }   // changed, made by another site, or the keys were lost
    }

    public async Task<UnsubscribeResult?> DescribeAsync(string? token)
    {
        if (Read(token) is not { } t || !await db.Users.AnyAsync(u => u.Id == t.UserId)) return null;
        return new UnsubscribeResult(t.Kind, await StoreNameAsync(t));
    }

    public async Task<UnsubscribeResult?> ApplyAsync(string? token)
    {
        if (Read(token) is not { } t) return null;
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == t.UserId);
        if (user is null) return null;
        switch (t.Kind)
        {
            case UnsubscribeKind.CartReminders: user.CartRemindersOff = true; break;
            case UnsubscribeKind.PriceAlerts: user.PriceAlertsOff = true; break;
            case UnsubscribeKind.StoreNews:
                db.StoreFollows.RemoveRange(await db.StoreFollows.Where(f => f.BuyerId == t.UserId && f.SellerId == t.StoreId).ToListAsync());
                break;
        }
        await db.SaveChangesAsync();
        return new UnsubscribeResult(t.Kind, await StoreNameAsync(t));
    }

    private async Task<string?> StoreNameAsync(UnsubscribeTarget t) => t.Kind != UnsubscribeKind.StoreNews ? null
        : await db.Users.AsNoTracking().Where(u => u.Id == t.StoreId).Select(u => u.StoreName ?? u.FullName).FirstOrDefaultAsync();
}
