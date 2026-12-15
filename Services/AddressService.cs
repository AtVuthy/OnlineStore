using OnlineStore.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;

namespace OnlineStore.Services;

/// <summary>Buyers' saved delivery addresses ("Home", "Work" …), picked at checkout.</summary>
public interface IAddressService
{
    Task<List<SavedAddress>> ListAsync(string userId);
    Task<SavedAddress?> GetAsync(string userId, int id);
    /// <summary>Adds (id null) or updates an address.</summary>
    Task<ServiceResult<SavedAddress>> SaveAsync(string userId, SavedAddress input, int? id = null);
    Task<ServiceResult> DeleteAsync(string userId, int id);
    Task<ServiceResult> SetDefaultAsync(string userId, int id);
    /// <summary>After checkout: keeps the address unless the buyer already has the same one. Returns whether one was added.</summary>
    /// <param name="addIfNew">false: only update the pin of an identical saved address.</param>
    Task<bool> RememberAsync(string userId, CheckoutViewModel order, bool addIfNew = true);
}

public class AddressService(ApplicationDbContext db, IStringLocalizer<SharedResource> L) : IAddressService
{
    public Task<List<SavedAddress>> ListAsync(string userId) =>
        db.SavedAddresses.AsNoTracking().Where(a => a.UserId == userId)
            .OrderByDescending(a => a.IsDefault).ThenBy(a => a.Label).ThenBy(a => a.SavedAddressId).ToListAsync();

    public Task<SavedAddress?> GetAsync(string userId, int id) =>
        db.SavedAddresses.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId && a.SavedAddressId == id);

    public async Task<ServiceResult<SavedAddress>> SaveAsync(string userId, SavedAddress input, int? id = null)
    {
        if (!Provinces.IsValid(input.Province)) return ServiceResult<SavedAddress>.Fail(L["Please choose your province or city."]);
        SavedAddress? a;
        var count = await db.SavedAddresses.CountAsync(x => x.UserId == userId);
        if (id is null)
        {
            if (count >= SavedAddress.MaxPerBuyer) return ServiceResult<SavedAddress>.Fail(L["You can keep up to {0} addresses. Please delete one first.", SavedAddress.MaxPerBuyer]);
            a = new SavedAddress { UserId = userId };
            db.SavedAddresses.Add(a);
        }
        else
        {
            a = await db.SavedAddresses.FirstOrDefaultAsync(x => x.UserId == userId && x.SavedAddressId == id);
            if (a is null) return ServiceResult<SavedAddress>.Fail(L["Address not found."]);
        }
        a.Label = input.Label.Trim();
        a.RecipientName = input.RecipientName.Trim();
        a.Phone = input.Phone.Trim();
        a.ShippingAddress = input.ShippingAddress.Trim();
        a.Province = input.Province;
        a.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        (a.Latitude, a.Longitude) = Geo.Clean(input.Latitude, input.Longitude);
        // The first address is the default one; choosing a new default clears the old.
        if (input.IsDefault || (id is null && count == 0))
        {
            await ClearDefault(userId, a.SavedAddressId);
            a.IsDefault = true;
        }
        else if (a.IsDefault)
        {
            a.IsDefault = false;
            await EnsureDefault(userId, a);
        }
        await db.SaveChangesAsync();
        return ServiceResult<SavedAddress>.Ok(a);
    }

    public async Task<ServiceResult> DeleteAsync(string userId, int id)
    {
        var a = await db.SavedAddresses.FirstOrDefaultAsync(x => x.UserId == userId && x.SavedAddressId == id);
        if (a is null) return ServiceResult.Fail(L["Address not found."]);
        db.SavedAddresses.Remove(a);
        if (a.IsDefault)
        {
            var next = await db.SavedAddresses.Where(x => x.UserId == userId && x.SavedAddressId != id).OrderBy(x => x.SavedAddressId).FirstOrDefaultAsync();
            if (next is not null) next.IsDefault = true;
        }
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> SetDefaultAsync(string userId, int id)
    {
        var a = await db.SavedAddresses.FirstOrDefaultAsync(x => x.UserId == userId && x.SavedAddressId == id);
        if (a is null) return ServiceResult.Fail(L["Address not found."]);
        await ClearDefault(userId, id);
        a.IsDefault = true;
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task<bool> RememberAsync(string userId, CheckoutViewModel o, bool addIfNew = true)
    {
        var all = await db.SavedAddresses.Where(x => x.UserId == userId).ToListAsync();
        static string N(string? s) => string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
        var pin = Geo.Clean(o.Latitude, o.Longitude);
        var same = all.FirstOrDefault(x => N(x.ShippingAddress) == N(o.ShippingAddress) && x.Province == o.Province && N(x.Phone) == N(o.Phone) && N(x.RecipientName) == N(o.RecipientName));
        if (same is not null)
        {
            // Same address: just remember a new pin.
            if (pin.Lat is not null && (same.Latitude != pin.Lat || same.Longitude != pin.Lng)) { (same.Latitude, same.Longitude) = pin; await db.SaveChangesAsync(); }
            return false;
        }
        if (!addIfNew || all.Count >= SavedAddress.MaxPerBuyer || !Provinces.IsValid(o.Province)) return false;
        var label = string.IsNullOrWhiteSpace(o.SaveAddressLabel) ? (all.Count == 0 ? L["Home"].Value : L["Address {0}", all.Count + 1].Value) : o.SaveAddressLabel.Trim();
        db.SavedAddresses.Add(new SavedAddress
        {
            UserId = userId, Label = label.Length > 40 ? label[..40] : label, RecipientName = o.RecipientName.Trim(), Phone = o.Phone.Trim(),
            ShippingAddress = o.ShippingAddress.Trim(), Province = o.Province!, Notes = string.IsNullOrWhiteSpace(o.Notes) ? null : o.Notes.Trim(),
            IsDefault = all.Count == 0, Latitude = pin.Lat, Longitude = pin.Lng
        });
        await db.SaveChangesAsync();
        return true;
    }

    private async Task ClearDefault(string userId, int exceptId)
    {
        foreach (var x in await db.SavedAddresses.Where(x => x.UserId == userId && x.IsDefault && x.SavedAddressId != exceptId).ToListAsync())
            x.IsDefault = false;
    }

    /// <summary>Keeps one default: when the default is switched off on edit, the oldest other address takes over.</summary>
    private async Task EnsureDefault(string userId, SavedAddress edited)
    {
        if (await db.SavedAddresses.AnyAsync(x => x.UserId == userId && x.IsDefault && x.SavedAddressId != edited.SavedAddressId)) return;
        var other = await db.SavedAddresses.Where(x => x.UserId == userId && x.SavedAddressId != edited.SavedAddressId).OrderBy(x => x.SavedAddressId).FirstOrDefaultAsync();
        if (other is not null) other.IsDefault = true; else edited.IsDefault = true;
    }
}
