using System.Data;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

public class PrizeInput
{
    public PrizeType? Type { get; set; }
    public decimal Value { get; set; }
    public int? ProductId { get; set; }
    public int Quantity { get; set; } = 1;
    public int Weight { get; set; } = 10;
}

public class GiveawayForm
{
    public int? GiveawayId { get; set; }
    public GiveawayKind Kind { get; set; } = GiveawayKind.LuckyDraw;
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public DateOnly StartsOn { get; set; } = DateOnly.FromDateTime(DateTime.Now);
    public DateOnly EndsOn { get; set; } = DateOnly.FromDateTime(DateTime.Now.AddMonths(1).AddDays(-DateTime.Now.Day));   // end of this month
    public decimal MinOrder { get; set; }
    public List<PrizeInput> Prizes { get; set; } = [];
}

/// <summary>What a spin of the wheel landed on.</summary>
public record SpinResult(int Index, int Slots, string Label, bool Won, string? CouponCode, int? PrizeOrderId);

/// <summary>
/// Store games: a lucky draw on a date, or a prize wheel after each order. The store creates the game, the marketplace approves it,
/// delivered orders give entries/spins, and prizes are handed out automatically (personal coupon, free delivery, points or a free product).
/// </summary>
public interface IGiveawayService
{
    Task<ServiceResult<Giveaway>> SaveAsync(string sellerId, GiveawayForm form);
    Task<ServiceResult> CancelAsync(string sellerId, int id);
    Task<ServiceResult> ReviewAsync(int id, bool approve, string? note, string adminName);
    Task<ServiceResult> StopAsync(int id, string? note, string adminName);
    Task<ServiceResult<SpinResult>> SpinAsync(long entryId, string buyerId);
    /// <summary>Adds entries for newly delivered orders and picks the winners of lucky draws that ended.</summary>
    Task SweepAsync(CancellationToken ct = default);
    Task<int> UnusedSpinsAsync(string buyerId);
    string PrizeLabel(GiveawayPrize prize);
}

public class GiveawayService(ApplicationDbContext db, INotifier notifier, IStringLocalizer<SharedResource> L, ILogger<GiveawayService> logger) : IGiveawayService
{
    private const string CodeLetters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public string PrizeLabel(GiveawayPrize p) => p.Type switch
    {
        PrizeType.CouponPercent => L["{0}% off coupon", p.Value.ToString("0.##")],
        PrizeType.CouponAmount => L["{0} off coupon", p.Value.Money()],
        PrizeType.FreeDelivery => L["Free delivery (up to {0})", p.Value.Money()],
        PrizeType.Points => L["{0} points", (int)p.Value],
        PrizeType.FreeProduct => L["Free: {0}", p.Product?.ProductName ?? ""],
        _ => L["Try again"]
    };

    public async Task<ServiceResult<Giveaway>> SaveAsync(string sellerId, GiveawayForm f)
    {
        ServiceResult<Giveaway> Fail(string e) => ServiceResult<Giveaway>.Fail(e);
        var seller = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == sellerId);
        if (seller?.SellerStatus != SellerStatus.Approved) return Fail(L["Only approved stores can run games."]);
        var title = f.Title?.Trim() ?? "";
        if (title.Length is < 3 or > 100) return Fail(L["Please enter a title (3 to 100 characters)."]);
        if (f.Description?.Length > 500) return Fail(L["The description can be up to 500 characters."]);
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (f.StartsOn < today) return Fail(L["The first day can't be in the past."]);
        if (f.EndsOn < f.StartsOn) return Fail(L["The last day must be on or after the first day."]);
        if (f.EndsOn.DayNumber - f.StartsOn.DayNumber + 1 > Giveaway.MaxDays) return Fail(L["A game can last at most {0} days.", Giveaway.MaxDays]);
        if (f.MinOrder is < 0 or > 10000) return Fail(L["The smallest order must be between $0 and $10,000."]);

        var rows = f.Prizes.Where(p => p.Type is not null).ToList();
        if (rows.Count == 0) return Fail(L["Please add at least one prize."]);
        if (rows.Count > Giveaway.MaxPrizes) return Fail(L["Up to {0} prizes.", Giveaway.MaxPrizes]);
        var ownProducts = await db.Products.Where(p => p.SellerId == sellerId && p.IsActive && !p.HiddenByAdmin && p.Approval == ProductApproval.Approved && !p.Variants.Any())
            .Select(p => p.ProductId).ToListAsync();
        foreach (var p in rows)
        {
            switch (p.Type)
            {
                case PrizeType.CouponPercent when p.Value is < 1 or > 90: return Fail(L["A % coupon must be between 1% and 90%."]);
                case PrizeType.CouponAmount when p.Value is < 0.5m or > 1000: return Fail(L["A $ coupon must be between $0.50 and $1,000."]);
                case PrizeType.FreeDelivery when p.Value is < 0.5m or > 50: return Fail(L["Free delivery must cover between $0.50 and $50."]);
                case PrizeType.Points when p.Value is < 1 or > 100000 || p.Value != Math.Floor(p.Value): return Fail(L["Points must be a whole number from 1 to 100,000."]);
                case PrizeType.FreeProduct when p.ProductId is null || !ownProducts.Contains(p.ProductId.Value): return Fail(L["Choose one of your listed products (without options) as the free product."]);
                case PrizeType.Nothing when f.Kind == GiveawayKind.LuckyDraw: return Fail(L["\"Try again\" is only for the prize wheel."]);
            }
            if (p.Type != PrizeType.Nothing && p.Quantity is < 1 or > 1000) return Fail(L["How many: from 1 to 1,000."]);
            if (f.Kind == GiveawayKind.SpinWheel && p.Weight is < 1 or > 100) return Fail(L["Chance must be from 1 to 100."]);
        }
        if (f.Kind == GiveawayKind.LuckyDraw)
        {
            var winners = rows.Sum(p => p.Quantity);
            if (winners > Giveaway.MaxWinners) return Fail(L["A lucky draw can have at most {0} winners.", Giveaway.MaxWinners]);
        }
        else
        {
            if (rows.Count < 2 || !rows.Any(p => p.Type == PrizeType.Nothing) || rows.All(p => p.Type == PrizeType.Nothing))
                return Fail(L["A prize wheel needs at least one prize and at least one \"Try again\" slot."]);
        }

        Giveaway? g;
        if (f.GiveawayId is { } id)
        {
            g = await db.Giveaways.Include(x => x.Prizes).FirstOrDefaultAsync(x => x.GiveawayId == id && x.SellerId == sellerId);
            if (g is null) return Fail(L["Game not found."]);
            if (!g.CanEdit) return Fail(L["This game was already approved, so it can't be changed."]);
            db.GiveawayPrizes.RemoveRange(g.Prizes);
            g.Prizes = [];
        }
        else
        {
            g = new Giveaway { SellerId = sellerId };
            db.Giveaways.Add(g);
        }
        g.Kind = f.Kind;
        g.Title = title;
        g.Description = string.IsNullOrWhiteSpace(f.Description) ? null : f.Description.Trim();
        g.StartsAtUtc = f.StartsOn.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
        g.EndsAtUtc = f.EndsOn.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
        g.MinOrder = Math.Round(f.MinOrder, 2);
        g.Status = GiveawayStatus.Pending;   // every change is checked again by the marketplace
        g.ReviewNote = null;
        for (var i = 0; i < rows.Count; i++)
        {
            var p = rows[i];
            g.Prizes.Add(new GiveawayPrize
            {
                Type = p.Type!.Value,
                Value = p.Type is PrizeType.FreeProduct or PrizeType.Nothing ? 0 : Math.Round(p.Value, 2),
                ProductId = p.Type == PrizeType.FreeProduct ? p.ProductId : null,
                Quantity = p.Type == PrizeType.Nothing ? 0 : p.Quantity,
                Weight = f.Kind == GiveawayKind.SpinWheel ? p.Weight : 1,
                SortOrder = i
            });
        }
        await db.SaveChangesAsync();
        await notifier.GiveawaySubmittedAsync(g.GiveawayId);
        return ServiceResult<Giveaway>.Ok(g);
    }

    public async Task<ServiceResult> CancelAsync(string sellerId, int id)
    {
        var g = await db.Giveaways.FirstOrDefaultAsync(x => x.GiveawayId == id && x.SellerId == sellerId);
        if (g is null) return ServiceResult.Fail(L["Game not found."]);
        if (!(g.CanEdit || g.Status == GiveawayStatus.Approved && g.StartsAtUtc > DateTime.UtcNow))
            return ServiceResult.Fail(L["A game that has started can only be stopped by the marketplace."]);
        g.Status = GiveawayStatus.Cancelled;
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> ReviewAsync(int id, bool approve, string? note, string adminName)
    {
        var g = await db.Giveaways.FirstOrDefaultAsync(x => x.GiveawayId == id);
        if (g is null) return ServiceResult.Fail(L["Game not found."]);
        if (g.Status != GiveawayStatus.Pending) return ServiceResult.Fail(L["This game is not waiting for approval."]);
        if (approve && g.EndsAtUtc <= DateTime.UtcNow) return ServiceResult.Fail(L["This game has already ended. Ask the store to choose new dates."]);
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(500, note.Trim().Length)];
        if (!approve && note is null) return ServiceResult.Fail(L["Please write why, so the store can fix it."]);
        g.Status = approve ? GiveawayStatus.Approved : GiveawayStatus.Rejected;
        g.ReviewNote = note;
        g.ReviewedBy = adminName;
        g.ReviewedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await notifier.GiveawayReviewedAsync(g.GiveawayId);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> StopAsync(int id, string? note, string adminName)
    {
        var g = await db.Giveaways.FirstOrDefaultAsync(x => x.GiveawayId == id);
        if (g is null) return ServiceResult.Fail(L["Game not found."]);
        if (g.Status != GiveawayStatus.Approved) return ServiceResult.Fail(L["Only an approved game can be stopped."]);
        if (string.IsNullOrWhiteSpace(note)) return ServiceResult.Fail(L["Please write why, so the store can fix it."]);
        g.Status = GiveawayStatus.Stopped;
        g.ReviewNote = note.Trim()[..Math.Min(500, note.Trim().Length)];
        g.ReviewedBy = adminName;
        g.ReviewedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await notifier.GiveawayReviewedAsync(g.GiveawayId);
        return ServiceResult.Ok();
    }

    public Task<int> UnusedSpinsAsync(string buyerId)
    {
        var cutoff = DateTime.UtcNow.AddDays(-Giveaway.SpinDaysAfterEnd);
        return db.GiveawayEntries.CountAsync(e => e.BuyerId == buyerId && e.UsedAtUtc == null && e.Giveaway!.Kind == GiveawayKind.SpinWheel
            && e.Giveaway.Status == GiveawayStatus.Approved && e.Giveaway.EndsAtUtc > cutoff);
    }

    public async Task<ServiceResult<SpinResult>> SpinAsync(long entryId, string buyerId)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var entry = await db.GiveawayEntries.Include(e => e.Giveaway!).ThenInclude(g => g.Prizes).ThenInclude(p => p.Product)
            .FirstOrDefaultAsync(e => e.GiveawayEntryId == entryId && e.BuyerId == buyerId);
        if (entry?.Giveaway is not { Kind: GiveawayKind.SpinWheel } g) return ServiceResult<SpinResult>.Fail(L["Spin not found."]);
        if (entry.UsedAtUtc is not null) return ServiceResult<SpinResult>.Fail(L["You already used this spin."]);
        if (!g.SpinsOpen) return ServiceResult<SpinResult>.Fail(L["This game is over."]);

        var slots = g.Prizes.OrderBy(p => p.SortOrder).ToList();
        var given = await db.GiveawayEntries.Where(e => e.GiveawayId == g.GiveawayId && e.PrizeId != null)
            .GroupBy(e => e.PrizeId!.Value).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        // Prizes that are all given away can't come up any more; "Try again" always can.
        var open = slots.Where(p => p.Type == PrizeType.Nothing || given.GetValueOrDefault(p.GiveawayPrizeId) < p.Quantity).ToList();
        var total = open.Sum(p => p.Weight);
        var ticket = total > 0 ? RandomNumberGenerator.GetInt32(total) : 0;
        var picked = total > 0 ? open.First(p => (ticket -= p.Weight) < 0) : open.First(p => p.Type == PrizeType.Nothing);

        entry.UsedAtUtc = DateTime.UtcNow;
        var won = picked.Type != PrizeType.Nothing;
        if (won) await AwardAsync(g, entry, picked);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        if (won) await NotifyWinAsync(entry);
        return ServiceResult<SpinResult>.Ok(new SpinResult(slots.IndexOf(picked), slots.Count, PrizeLabel(picked), won, entry.CouponCode, entry.PrizeOrderId));
    }

    public async Task SweepAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var active = await db.Giveaways.Where(g => g.Status == GiveawayStatus.Approved && g.StartsAtUtc <= now && g.DrawnAtUtc == null
                && g.EndsAtUtc > now.AddDays(-Giveaway.SpinDaysAfterEnd)).ToListAsync(ct);
        foreach (var g in active)
        {
            var newEntries = await AddEntriesAsync(g, ct);
            foreach (var e in newEntries)
                try { await notifier.GiveawayEntryAsync(e.GiveawayEntryId); } catch (Exception ex) { logger.LogWarning(ex, "Entry e-mail failed"); }
            if (g.Kind == GiveawayKind.LuckyDraw && g.EndsAtUtc <= now) await DrawAsync(g, ct);
        }
    }

    /// <summary>One entry per delivered order of this store (in the game's dates, big enough, not a prize order).</summary>
    private async Task<List<GiveawayEntry>> AddEntriesAsync(Giveaway g, CancellationToken ct)
    {
        var id = g.GiveawayId;
        var rows = await db.OrderItems
            .Where(i => i.SellerId == g.SellerId && i.FulfilmentStatus == FulfilmentStatus.Delivered && i.UnitPrice > 0
                        && i.DeliveredAtUtc >= g.StartsAtUtc && i.DeliveredAtUtc < g.EndsAtUtc && i.Order!.Status != OrderStatus.Cancelled
                        && !db.GiveawayEntries.Any(e => e.GiveawayId == id && e.OrderId == i.OrderId))
            .GroupBy(i => new { i.OrderId, i.Order!.BuyerId })
            .Select(x => new { x.Key.OrderId, x.Key.BuyerId, Total = x.Sum(i => i.UnitPrice * i.Quantity - i.DiscountAmount) })
            .ToListAsync(ct);
        var added = rows.Where(r => r.Total >= g.MinOrder)
            .Select(r => new GiveawayEntry { GiveawayId = id, OrderId = r.OrderId, BuyerId = r.BuyerId }).ToList();
        if (added.Count == 0) return added;
        db.GiveawayEntries.AddRange(added);
        await db.SaveChangesAsync(ct);
        return added;
    }

    /// <summary>Picks the winners at random: every entry is one ticket, a buyer wins at most one prize.</summary>
    private async Task DrawAsync(Giveaway g, CancellationToken ct)
    {
        await db.Entry(g).Collection(x => x.Prizes).Query().Include(p => p.Product).LoadAsync(ct);
        var entries = await db.GiveawayEntries.Where(e => e.GiveawayId == g.GiveawayId).ToListAsync(ct);
        var winners = new List<GiveawayEntry>();
        var pool = entries.ToList();
        foreach (var prize in g.Prizes.Where(p => p.Type != PrizeType.Nothing).OrderBy(p => p.SortOrder))
        {
            for (var n = 0; n < prize.Quantity && pool.Count > 0; n++)
            {
                var entry = pool[RandomNumberGenerator.GetInt32(pool.Count)];
                pool.RemoveAll(e => e.BuyerId == entry.BuyerId);
                entry.PrizeId = prize.GiveawayPrizeId;
                entry.Prize = prize;
                await AwardAsync(g, entry, prize);
                winners.Add(entry);
            }
        }
        foreach (var e in entries) e.UsedAtUtc = DateTime.UtcNow;
        g.Status = GiveawayStatus.Drawn;
        g.DrawnAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        foreach (var w in winners) await NotifyWinAsync(w);
        try { await notifier.GiveawayDrawnAsync(g.GiveawayId); } catch (Exception ex) { logger.LogWarning(ex, "Draw e-mail failed"); }
    }

    /// <summary>Gives the prize: a personal store coupon, points, or a free product sent as a $0 order.</summary>
    private async Task AwardAsync(Giveaway g, GiveawayEntry entry, GiveawayPrize prize)
    {
        entry.PrizeId = prize.GiveawayPrizeId;
        switch (prize.Type)
        {
            case PrizeType.CouponPercent:
                entry.CouponCode = await CouponAsync(g, entry.BuyerId, CouponType.Percent, prize.Value);
                break;
            case PrizeType.CouponAmount:
            case PrizeType.FreeDelivery:
                entry.CouponCode = await CouponAsync(g, entry.BuyerId, CouponType.Fixed, prize.Value);
                break;
            case PrizeType.Points:
                db.PointsTransactions.Add(new PointsTransaction { UserId = entry.BuyerId, Points = (int)prize.Value, Reason = PointsReason.GiveawayPrize, Note = Cut(g.Title, 200) });
                break;
            case PrizeType.FreeProduct:
                var order = await PrizeOrderAsync(g, entry, prize);
                if (order is null)   // sold out or no longer listed: a coupon worth the product instead
                    entry.CouponCode = await CouponAsync(g, entry.BuyerId, CouponType.Fixed, prize.Product?.Price ?? 1);
                else
                {
                    await db.SaveChangesAsync();
                    entry.PrizeOrderId = order.OrderId;
                }
                break;
        }
    }

    private async Task<string> CouponAsync(Giveaway g, string buyerId, CouponType type, decimal value)
    {
        string code;
        do code = "WIN" + new string(Enumerable.Range(0, 7).Select(_ => CodeLetters[RandomNumberGenerator.GetInt32(CodeLetters.Length)]).ToArray());
        while (await db.Coupons.AnyAsync(c => c.Code == code) || db.Coupons.Local.Any(c => c.Code == code));
        db.Coupons.Add(new Coupon
        {
            Code = code, SellerId = g.SellerId, Type = type, Value = value, OnlyForUserId = buyerId,
            Description = Cut(L["Prize: {0}", g.Title], 200),
            UsageLimit = 1, PerBuyerLimit = 1, EndsAtUtc = DateTime.UtcNow.AddDays(30)
        });
        return code;
    }

    private async Task<Order?> PrizeOrderAsync(Giveaway g, GiveawayEntry entry, GiveawayPrize prize)
    {
        var product = await db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.ProductId == prize.ProductId && p.SellerId == g.SellerId);
        if (product is null || !product.IsActive || product.HiddenByAdmin || product.Approval != ProductApproval.Approved || product.Stock < 1 || product.Variants.Count > 0) return null;
        var from = await db.Orders.AsNoTracking().FirstAsync(o => o.OrderId == entry.OrderId);   // send it where the winning order went
        var name = "🎁 " + product.ProductName;
        var line = new OrderItem { ProductId = product.ProductId, ProductName = name.Length > 250 ? name[..250] : name, SellerId = g.SellerId, Quantity = 1, UnitPrice = 0 };
        line.ApplyMoney(0, 0, 0);
        var order = new Order
        {
            OrderNumber = OrderService.GenerateOrderNumber(), BuyerId = entry.BuyerId,
            RecipientName = from.RecipientName, Phone = from.Phone, ShippingAddress = from.ShippingAddress, Province = from.Province,
            Latitude = from.Latitude, Longitude = from.Longitude, Notes = Cut(L["Prize: {0}", g.Title], 500),
            Items = [line],
            Payment = new Payment { PaymentMethod = PaymentMethod.CashOnDelivery, Amount = 0, Status = PaymentStatus.Paid, PaidAtUtc = DateTime.UtcNow, ConfirmedBy = "Store game prize" }
        };
        product.Stock -= 1;
        db.Orders.Add(order);
        return order;
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    private async Task NotifyWinAsync(GiveawayEntry entry)
    {
        try
        {
            await notifier.PrizeWonAsync(entry.GiveawayEntryId);
            if (entry.PrizeOrderId is { } oid) await notifier.OrderPlacedAsync(oid);   // the store sees the free order to send
        }
        catch (Exception ex) { logger.LogWarning(ex, "Prize e-mail failed"); }
    }
}

public class GiveawaySweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<GiveawaySweepService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Giveaways:IntervalSeconds (default 60) – how often entries are added and draws are made.
        var every = TimeSpan.FromSeconds(Math.Clamp(config.GetValue("Giveaways:IntervalSeconds", 60), 2, 3600));
        await Task.Delay(TimeSpan.FromSeconds(Math.Min(10, every.TotalSeconds)), stoppingToken);
        using var timer = new PeriodicTimer(every);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IGiveawayService>().SweepAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Store games sweep failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
