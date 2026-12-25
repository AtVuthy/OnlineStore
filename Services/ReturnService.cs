using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>
/// Returns after delivery:
///   buyer asks (within Store:ReturnDays, before the seller is paid out) → seller approves (buyer sends it back) or refuses
///   → buyer can ask the marketplace to decide (after a refusal, or when the seller hasn't answered in Store:ReturnAnswerDays)
///   → refund: the buyer's money goes into the order's "refund due" (sent by an admin), the seller's earning and the
///     commission go down, and the item can go back into stock.
/// </summary>
public interface IReturnService
{
    /// <summary>Why this item can't be returned now (null = it can), and how many units are left to return.</summary>
    (string? Reason, int MaxQuantity) Eligibility(OrderItem item);
    Task<ServiceResult<int>> CreateAsync(string buyerId, int orderItemId, int quantity, ReturnReason reason, string description, IReadOnlyList<IFormFile> photos);
    Task<ServiceResult> CancelAsync(int id, string buyerId);
    Task<ServiceResult> DisputeAsync(int id, string buyerId, string? note);
    Task<ServiceResult> ApproveAsync(int id, string? sellerId, string? note, bool keepItem);
    Task<ServiceResult> RejectAsync(int id, string sellerId, string note);
    Task<ServiceResult> ReceivedAsync(int id, string? sellerId, bool restock);
    Task<ServiceResult> AdminDecideAsync(int id, bool refund, bool keepItem, string note, string admin);
    bool CanDispute(ReturnRequest r);
    Task<int> OpenCountForSellerAsync(string sellerId);
}

public class ReturnService(ApplicationDbContext db, INotifier notifier, IReturnPhotos photosStore, IOptions<StoreSettings> options,
    IStringLocalizer<SharedResource> L, ILogger<ReturnService> logger) : IReturnService
{
    private StoreSettings S => options.Value;
    public const int MaxPhotos = 3;

    public (string? Reason, int MaxQuantity) Eligibility(OrderItem item)
    {
        var left = item.Quantity - item.Returns.Where(r => r.Status == ReturnStatus.Refunded).Sum(r => r.Quantity);
        if (item.FulfilmentStatus != FulfilmentStatus.Delivered || item.DeliveredAtUtc is null) return (L["Only delivered items can be returned."], 0);
        if (item.Returns.Any(r => r.IsOpen)) return (L["There is already a return request for this item."], 0);
        if (left <= 0) return (L["This item was already refunded."], 0);
        if (item.DeliveredAtUtc.Value.AddDays(S.ReturnDays) < DateTime.UtcNow)
            return (L["Returns are possible for {0} days after delivery. Please message the store instead.", S.ReturnDays], 0);
        if (item.PayoutId is not null) return (L["The store has already been paid for this item. Please message the store or contact us."], 0);
        return (null, left);
    }

    public bool CanDispute(ReturnRequest r) =>
        r.Status == ReturnStatus.Rejected
        || (r.Status == ReturnStatus.Requested && r.CreatedAtUtc.AddDays(S.ReturnAnswerDays) <= DateTime.UtcNow)
        || (r.Status == ReturnStatus.Approved && !r.KeepItem && (r.AnsweredAtUtc ?? r.CreatedAtUtc).AddDays(S.ReturnAnswerDays * 3) <= DateTime.UtcNow);

    public Task<int> OpenCountForSellerAsync(string sellerId) =>
        db.ReturnRequests.CountAsync(r => r.SellerId == sellerId && (r.Status == ReturnStatus.Requested || r.Status == ReturnStatus.Approved));

    public async Task<ServiceResult<int>> CreateAsync(string buyerId, int orderItemId, int quantity, ReturnReason reason, string description, IReadOnlyList<IFormFile> photos)
    {
        var item = await db.OrderItems.Include(i => i.Order).Include(i => i.Returns)
            .FirstOrDefaultAsync(i => i.OrderItemId == orderItemId && i.Order!.BuyerId == buyerId);
        if (item is null) return ServiceResult<int>.Fail(L["Order item not found."]);
        var (why, max) = Eligibility(item);
        if (why is not null) return ServiceResult<int>.Fail(why);
        if (quantity < 1 || quantity > max) return ServiceResult<int>.Fail(L["You can return between 1 and {0}.", max]);
        description = description.Trim();
        if (description.Length < 10) return ServiceResult<int>.Fail(L["Please describe the problem (at least 10 characters)."]);
        if (photos.Count > MaxPhotos) return ServiceResult<int>.Fail(L["You can add up to {0} photos.", MaxPhotos]);
        if (reason is ReturnReason.Damaged or ReturnReason.WrongItem or ReturnReason.MissingParts && photos.Count == 0)
            return ServiceResult<int>.Fail(L["Please add at least one photo that shows the problem."]);

        var names = new List<string>();
        foreach (var f in photos)
        {
            var (name, error) = await photosStore.SaveAsync(f);
            if (error is not null) { foreach (var n in names) photosStore.Delete(n); return ServiceResult<int>.Fail(error); }
            names.Add(name!);
        }
        var r = new ReturnRequest
        {
            OrderItemId = item.OrderItemId, BuyerId = buyerId, SellerId = item.SellerId, Quantity = quantity, Reason = reason,
            Description = description, Photos = names.Count > 0 ? string.Join(';', names) : null,
            ReturnNumber = "RT-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()
        };
        db.ReturnRequests.Add(r);
        await db.SaveChangesAsync();
        r.ReturnNumber = $"RT-{r.ReturnRequestId:D6}";
        await db.SaveChangesAsync();
        logger.LogInformation("Return {Return} requested for order item {Item} ({Qty})", r.ReturnNumber, item.OrderItemId, quantity);
        await notifier.ReturnUpdatedAsync(r.ReturnRequestId);
        return ServiceResult<int>.Ok(r.ReturnRequestId);
    }

    private Task<ReturnRequest?> Load(int id) => db.ReturnRequests
        .Include(r => r.OrderItem).ThenInclude(i => i!.Order).ThenInclude(o => o!.Payment)
        .Include(r => r.OrderItem).ThenInclude(i => i!.Order).ThenInclude(o => o!.GiftCard)
        .Include(r => r.OrderItem).ThenInclude(i => i!.Returns)
        .Include(r => r.OrderItem).ThenInclude(i => i!.Product)
        .Include(r => r.OrderItem).ThenInclude(i => i!.Variant)
        .FirstOrDefaultAsync(r => r.ReturnRequestId == id);

    public async Task<ServiceResult> CancelAsync(int id, string buyerId)
    {
        var r = await Load(id);
        if (r is null || r.BuyerId != buyerId) return ServiceResult.Fail(L["Return request not found."]);
        if (r.Status is not (ReturnStatus.Requested or ReturnStatus.Rejected or ReturnStatus.Approved))
            return ServiceResult.Fail(L["This return can no longer be withdrawn."]);
        r.Status = ReturnStatus.Cancelled; r.ClosedAtUtc = DateTime.UtcNow;
        return await SaveAndNotify(r);
    }

    public async Task<ServiceResult> DisputeAsync(int id, string buyerId, string? note)
    {
        var r = await Load(id);
        if (r is null || r.BuyerId != buyerId) return ServiceResult.Fail(L["Return request not found."]);
        if (!CanDispute(r)) return ServiceResult.Fail(L["You can ask us to decide after the store refuses, or if it hasn't answered within {0} days.", S.ReturnAnswerDays]);
        r.Status = ReturnStatus.Disputed; r.DisputedAtUtc = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(note))
        {
            var text = r.Description + "\n\n" + L["Buyer, asking the marketplace:"] + " " + note.Trim();
            r.Description = text.Length > 1000 ? text[..1000] : text;
        }
        return await SaveAndNotify(r);
    }

    public async Task<ServiceResult> ApproveAsync(int id, string? sellerId, string? note, bool keepItem)
    {
        var r = await Load(id);
        if (r is null || (sellerId is not null && r.SellerId != sellerId)) return ServiceResult.Fail(L["Return request not found."]);
        if (r.Status is not (ReturnStatus.Requested or ReturnStatus.Rejected)) return ServiceResult.Fail(L["This return was already answered."]);
        if (!keepItem && string.IsNullOrWhiteSpace(note)) return ServiceResult.Fail(L["Tell the buyer how to send the item back (address, or that you will pick it up)."]);
        r.SellerNote = note?.Trim(); r.KeepItem = keepItem; r.AnsweredAtUtc = DateTime.UtcNow;
        if (keepItem) Refund(r, restock: false);
        else r.Status = ReturnStatus.Approved;
        return await SaveAndNotify(r);
    }

    public async Task<ServiceResult> RejectAsync(int id, string sellerId, string note)
    {
        var r = await Load(id);
        if (r is null || r.SellerId != sellerId) return ServiceResult.Fail(L["Return request not found."]);
        if (r.Status != ReturnStatus.Requested) return ServiceResult.Fail(L["This return was already answered."]);
        if (string.IsNullOrWhiteSpace(note)) return ServiceResult.Fail(L["Please tell the buyer why."]);
        r.SellerNote = note.Trim(); r.Status = ReturnStatus.Rejected; r.AnsweredAtUtc = DateTime.UtcNow;
        return await SaveAndNotify(r);
    }

    public async Task<ServiceResult> ReceivedAsync(int id, string? sellerId, bool restock)
    {
        var r = await Load(id);
        if (r is null || (sellerId is not null && r.SellerId != sellerId)) return ServiceResult.Fail(L["Return request not found."]);
        if (r.Status != ReturnStatus.Approved) return ServiceResult.Fail(L["This return is not waiting for the item."]);
        Refund(r, restock);
        return await SaveAndNotify(r);
    }

    public async Task<ServiceResult> AdminDecideAsync(int id, bool refund, bool keepItem, string note, string admin)
    {
        var r = await Load(id);
        if (r is null) return ServiceResult.Fail(L["Return request not found."]);
        if (!r.IsOpen) return ServiceResult.Fail(L["This return is already finished."]);
        if (string.IsNullOrWhiteSpace(note)) return ServiceResult.Fail(L["Please write a note for the buyer and the store."]);
        r.AdminNote = note.Trim();
        if (!refund) { r.Status = ReturnStatus.Closed; r.ClosedAtUtc = DateTime.UtcNow; }
        else if (keepItem) { r.KeepItem = true; Refund(r, restock: false); }
        else { r.Status = ReturnStatus.Approved; r.AnsweredAtUtc ??= DateTime.UtcNow; }
        logger.LogInformation("Return {Return}: {Admin} decided {Decision}", r.ReturnNumber, admin, refund ? keepItem ? "refund, keep item" : "send back" : "close");
        return await SaveAndNotify(r);
    }

    /// <summary>
    /// Works on what is still unrefunded on the line, so several partial returns add up exactly:
    /// buyer refund = seller deduction + commission returned − marketplace coupon share.
    /// </summary>
    private void Refund(ReturnRequest r, bool restock)
    {
        var item = r.OrderItem!;
        var done = item.Returns.Where(x => x.Status == ReturnStatus.Refunded && x.ReturnRequestId != r.ReturnRequestId).ToList();
        var remainingQty = item.Quantity - done.Sum(x => x.Quantity);
        var share = (decimal)r.Quantity / remainingQty;
        decimal Part(decimal v) => Math.Round(v * share, 2, MidpointRounding.AwayFromZero);

        var buyerLeft = item.NetTotal - done.Sum(x => x.RefundAmount);
        var productEarning = item.SellerEarning - item.DeliveryShare + item.DriverFee;   // delivery money is not refunded
        r.RefundAmount = Part(buyerLeft);
        r.SellerDeduction = Part(productEarning);
        r.CommissionReturned = Part(item.CommissionAmount);
        item.SellerEarning -= r.SellerDeduction;
        item.CommissionAmount -= r.CommissionReturned;
        r.VatReturned = Part(item.VatAmount);      // the VAT inside the refunded share goes back too
        item.VatReturned += r.VatReturned;
        item.VatAmount -= r.VatReturned;

        // Paid: the gift card gets its part back first, the rest is refunded. Not paid yet: the buyer simply owes less.
        item.Order!.ApplyReduction(r.RefundAmount, r.ReturnNumber);
        if (restock && !r.KeepItem)
        {
            if (item.Variant is not null) item.Variant.Stock += r.Quantity;
            if (item.Product is not null) item.Product.Stock += r.Quantity;
            r.Restocked = true;
        }
        r.Status = ReturnStatus.Refunded;
        r.ClosedAtUtc = DateTime.UtcNow;
        logger.LogInformation("Return {Return} refunded: {Amount} to the buyer, {Deduction} from the seller", r.ReturnNumber, r.RefundAmount, r.SellerDeduction);
    }

    private async Task<ServiceResult> SaveAndNotify(ReturnRequest r)
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return ServiceResult.Fail(L["Someone else changed this at the same time. Please reload and try again."]); }
        await notifier.ReturnUpdatedAsync(r.ReturnRequestId);
        return ServiceResult.Ok();
    }
}

/// <summary>Return photos: kept in App_Data/returns, shown only to the buyer, the store and admins.</summary>
public interface IReturnPhotos
{
    Task<(string? Name, string? Error)> SaveAsync(IFormFile file);
    (Stream Stream, string ContentType)? Open(string? name);
    void Delete(string name);
}

public class ReturnPhotos(IWebHostEnvironment env, IStringLocalizer<SharedResource> L) : IReturnPhotos
{
    private static readonly Dictionary<string, string> Types = new() { [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".png"] = "image/png", [".webp"] = "image/webp" };
    private string Folder => Path.Combine(env.ContentRootPath, "App_Data", "returns");

    public async Task<(string? Name, string? Error)> SaveAsync(IFormFile file)
    {
        if (file.Length == 0) return (null, L["The uploaded file is empty."]);
        if (file.Length > 5 * 1024 * 1024) return (null, L["Each photo must be 5 MB or smaller."]);
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!Types.ContainsKey(ext) || !OnlineStore.Helpers.FileSignature.Matches(ext, await OnlineStore.Helpers.FileSignature.ReadHeadAsync(file))) return (null, L["Please upload JPG, PNG or WEBP photos."]);
        Directory.CreateDirectory(Folder);
        var name = $"{Guid.NewGuid():N}{ext}";
        await using var stream = File.Create(Path.Combine(Folder, name));
        await file.CopyToAsync(stream);
        return (name, null);
    }

    public (Stream Stream, string ContentType)? Open(string? name)
    {
        if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) || !Types.TryGetValue(Path.GetExtension(name).ToLowerInvariant(), out var type)) return null;
        var path = Path.Combine(Folder, name);
        return File.Exists(path) ? (File.OpenRead(path), type) : null;
    }

    public void Delete(string name)
    {
        if (name != Path.GetFileName(name)) return;
        try { File.Delete(Path.Combine(Folder, name)); } catch (IOException) { }
    }
}
