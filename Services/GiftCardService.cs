using System.Net.Mail;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

public record GiftCardCheck(bool Ok, string? Error, GiftCard? Card);

public interface IGiftCardService
{
    Task<GiftCardCheck> CheckAsync(string? code);
    /// <summary>Makes a card (admin, or when a purchase is confirmed) and e-mails it to the recipient.</summary>
    Task<ServiceResult<GiftCard>> IssueAsync(decimal amount, int months, string issuedBy, string? recipientName, string? recipientEmail, string? message, string? buyerId = null);
    Task<ServiceResult> VoidAsync(int giftCardId, string admin, string? reason);
    Task<ServiceResult<GiftCardPurchase>> RequestPurchaseAsync(string buyerId, decimal amount, string? recipientName, string? recipientEmail, string? message, string? transferReference);
    Task<ServiceResult> ConfirmPurchaseAsync(int purchaseId, string admin);
    Task<ServiceResult> DeclinePurchaseAsync(int purchaseId, string admin, string? note);
}

/// <summary>Codes, redeeming at checkout, and the card's history.</summary>
public static class GiftCardCodes
{
    // No 0/O or 1/I/L: a code read out on the phone or copied from a screenshot can't be mixed up.
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int Groups = 4, GroupLength = 4;

    /// <summary>16 random symbols of a 31-symbol alphabet: about 79 bits, so a code can't be guessed.</summary>
    public static string New()
    {
        var chars = new char[Groups * GroupLength];
        for (var i = 0; i < chars.Length; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return Format(new string(chars));
    }

    /// <summary>Accepts the code the way people type it (any case, spaces, dashes, with or without GC) and returns the stored form, or null.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var s = new string(input.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (s.StartsWith("GC") && s.Length == Groups * GroupLength + 2) s = s[2..];
        if (s.Length != Groups * GroupLength || s.Any(c => !Alphabet.Contains(c))) return null;
        return Format(s);
    }

    private static string Format(string s) => "GC-" + string.Join("-", Enumerable.Range(0, Groups).Select(g => s.Substring(g * GroupLength, GroupLength)));

    public static async Task<(GiftCard? Card, string? Error)> FindUsableAsync(ApplicationDbContext db, string? code, IStringLocalizer<SharedResource> L)
    {
        var normal = Normalize(code);
        if (normal is null) return (null, L["This gift card code is not valid. Please check it and try again."]);
        var card = await db.GiftCards.FirstOrDefaultAsync(c => c.Code == normal);
        if (card is null) return (null, L["This gift card code is not valid. Please check it and try again."]);
        if (card.Status == GiftCardStatus.Voided) return (null, L["This gift card can no longer be used."]);
        if (card.IsExpired) return (null, L["This gift card expired on {0}.", card.ExpiresAtUtc.ToLocalTime().ToDate()]);
        if (card.Balance <= 0) return (null, L["This gift card has no balance left."]);
        return (card, null);
    }
}

public class GiftCardService(ApplicationDbContext db, INotifier notifier, IStringLocalizer<SharedResource> L, ILogger<GiftCardService> logger) : IGiftCardService
{
    public async Task<GiftCardCheck> CheckAsync(string? code)
    {
        var normal = GiftCardCodes.Normalize(code);
        var card = normal is null ? null : await db.GiftCards.AsNoTracking().FirstOrDefaultAsync(c => c.Code == normal);
        if (card is null) return new(false, L["This gift card code is not valid. Please check it and try again."], null);
        if (card.Status == GiftCardStatus.Voided) return new(false, L["This gift card can no longer be used."], card);
        if (card.IsExpired) return new(false, L["This gift card expired on {0}.", card.ExpiresAtUtc.ToLocalTime().ToDate()], card);
        if (card.Balance <= 0) return new(false, L["This gift card has no balance left."], card);
        return new(true, null, card);
    }

    public async Task<ServiceResult<GiftCard>> IssueAsync(decimal amount, int months, string issuedBy, string? recipientName, string? recipientEmail, string? message, string? buyerId = null)
    {
        amount = Math.Round(amount, 2);
        if (amount < GiftCard.MinAmount || amount > GiftCard.MaxAmount)
            return ServiceResult<GiftCard>.Fail(L["A gift card is worth between {0} and {1}.", GiftCard.MinAmount.Money(), GiftCard.MaxAmount.Money()]);
        if (months < 1 || months > GiftCard.MaxMonths) return ServiceResult<GiftCard>.Fail(L["A gift card is valid for 1 to {0} months.", GiftCard.MaxMonths]);
        recipientEmail = Clean(recipientEmail);
        if (recipientEmail is not null && !IsEmail(recipientEmail)) return ServiceResult<GiftCard>.Fail(L["Please enter a valid e-mail address."]);

        var card = new GiftCard
        {
            Code = GiftCardCodes.New(), InitialAmount = amount, Balance = amount, ExpiresAtUtc = DateTime.UtcNow.AddMonths(months),
            IssuedBy = issuedBy, BuyerId = buyerId, RecipientName = Clean(recipientName, 100), RecipientEmail = recipientEmail, Message = Clean(message, 300)
        };
        card.Entries.Add(new GiftCardEntry { Kind = GiftCardEntryKind.Issued, Amount = amount, BalanceAfter = amount, Note = issuedBy });
        db.GiftCards.Add(card);
        await db.SaveChangesAsync();
        try { await notifier.GiftCardIssuedAsync(card.GiftCardId); }
        catch (Exception ex) { logger.LogWarning(ex, "Could not send gift card {Id}", card.GiftCardId); }
        return ServiceResult<GiftCard>.Ok(card);
    }

    public async Task<ServiceResult> VoidAsync(int giftCardId, string admin, string? reason)
    {
        var card = await db.GiftCards.Include(c => c.Entries).FirstOrDefaultAsync(c => c.GiftCardId == giftCardId);
        if (card is null) return ServiceResult.Fail(L["Gift card not found."]);
        if (card.Status == GiftCardStatus.Voided) return ServiceResult.Fail(L["This gift card is already voided."]);
        var left = card.Balance;
        card.Status = GiftCardStatus.Voided;
        card.VoidedAtUtc = DateTime.UtcNow;
        card.VoidReason = Clean(reason, 300);
        card.Balance = 0;
        card.Entries.Add(new GiftCardEntry { Kind = GiftCardEntryKind.Voided, Amount = -left, BalanceAfter = 0, Note = $"{admin}: {card.VoidReason}" });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return ServiceResult.Fail(L["Someone else changed this at the same time. Please reload and try again."]); }
        logger.LogInformation("Gift card {Id} voided by {Admin}, {Left} was left", card.GiftCardId, admin, left);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult<GiftCardPurchase>> RequestPurchaseAsync(string buyerId, decimal amount, string? recipientName, string? recipientEmail, string? message, string? transferReference)
    {
        amount = Math.Round(amount, 2);
        if (amount < GiftCard.MinAmount || amount > GiftCard.MaxAmount)
            return ServiceResult<GiftCardPurchase>.Fail(L["A gift card is worth between {0} and {1}.", GiftCard.MinAmount.Money(), GiftCard.MaxAmount.Money()]);
        recipientEmail = Clean(recipientEmail);
        if (recipientEmail is not null && !IsEmail(recipientEmail)) return ServiceResult<GiftCardPurchase>.Fail(L["Please enter a valid e-mail address."]);
        var reference = Clean(transferReference, 100);
        if (reference is null) return ServiceResult<GiftCardPurchase>.Fail(L["Please enter the reference number of your bank transfer."]);
        if (await db.GiftCardPurchases.CountAsync(p => p.BuyerId == buyerId && p.Status == GiftCardPurchaseStatus.Pending) >= 5)
            return ServiceResult<GiftCardPurchase>.Fail(L["You already have 5 gift card purchases waiting. Please wait until the marketplace has checked them."]);
        var purchase = new GiftCardPurchase
        {
            BuyerId = buyerId, Amount = amount, RecipientName = Clean(recipientName, 100), RecipientEmail = recipientEmail,
            Message = Clean(message, 300), TransferReference = reference
        };
        db.GiftCardPurchases.Add(purchase);
        await db.SaveChangesAsync();
        return ServiceResult<GiftCardPurchase>.Ok(purchase);
    }

    public async Task<ServiceResult> ConfirmPurchaseAsync(int purchaseId, string admin)
    {
        var p = await db.GiftCardPurchases.FirstOrDefaultAsync(x => x.GiftCardPurchaseId == purchaseId);
        if (p is null) return ServiceResult.Fail(L["Purchase not found."]);
        if (p.Status != GiftCardPurchaseStatus.Pending) return ServiceResult.Fail(L["This purchase was already handled."]);
        // The card and the purchase are saved together, so one purchase can never make two cards.
        var card = new GiftCard
        {
            Code = GiftCardCodes.New(), InitialAmount = p.Amount, Balance = p.Amount, ExpiresAtUtc = DateTime.UtcNow.AddMonths(GiftCard.DefaultMonths),
            IssuedBy = "purchase", BuyerId = p.BuyerId, RecipientName = p.RecipientName, RecipientEmail = p.RecipientEmail, Message = p.Message
        };
        card.Entries.Add(new GiftCardEntry { Kind = GiftCardEntryKind.Issued, Amount = p.Amount, BalanceAfter = p.Amount, Note = "Bought, transfer " + p.TransferReference });
        p.Status = GiftCardPurchaseStatus.Paid;
        p.ProcessedAtUtc = DateTime.UtcNow;
        p.ProcessedBy = admin;
        p.GiftCard = card;
        db.GiftCards.Add(card);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return ServiceResult.Fail(L["Someone else changed this at the same time. Please reload and try again."]); }
        try { await notifier.GiftCardIssuedAsync(card.GiftCardId); }
        catch (Exception ex) { logger.LogWarning(ex, "Could not send gift card {Id}", card.GiftCardId); }
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeclinePurchaseAsync(int purchaseId, string admin, string? note)
    {
        var p = await db.GiftCardPurchases.FirstOrDefaultAsync(x => x.GiftCardPurchaseId == purchaseId);
        if (p is null) return ServiceResult.Fail(L["Purchase not found."]);
        if (p.Status != GiftCardPurchaseStatus.Pending) return ServiceResult.Fail(L["This purchase was already handled."]);
        if (Clean(note, 300) is not { } why) return ServiceResult.Fail(L["Please write the reason for the buyer."]);
        p.Status = GiftCardPurchaseStatus.Declined;
        p.ProcessedAtUtc = DateTime.UtcNow;
        p.ProcessedBy = admin;
        p.Note = why;
        await db.SaveChangesAsync();
        try { await notifier.GiftCardPurchaseDeclinedAsync(p.GiftCardPurchaseId); }
        catch (Exception ex) { logger.LogWarning(ex, "Could not tell the buyer about purchase {Id}", p.GiftCardPurchaseId); }
        return ServiceResult.Ok();
    }

    private static string? Clean(string? s, int max = 256) => string.IsNullOrWhiteSpace(s) ? null : s.Trim() is { Length: > 0 } t ? (t.Length <= max ? t : t[..max]) : null;
    private static bool IsEmail(string s) => s.Length <= 256 && MailAddress.TryCreate(s, out var a) && a.Address == s && s.Contains('.');
}
