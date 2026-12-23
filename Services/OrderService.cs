using OnlineStore.Helpers;
using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;

namespace OnlineStore.Services;

public interface IOrderService
{
    Task<ServiceResult<Order>> PlaceOrderAsync(string buyerId, CheckoutViewModel input);
    Task<ServiceResult> CancelByBuyerAsync(int orderId, string buyerId, string? reason);
    Task<ServiceResult> CancelByAdminAsync(int orderId, string adminUser, string? reason);
    Task<ServiceResult> ShipItemAsync(int orderItemId, string sellerId, string? trackingNumber, int? courierId = null, string? driverName = null, string? driverPhone = null);
    /// <summary>
    /// The seller gives (or changes) a discount on their own items before delivery: an amount or a percent, with a reason.
    /// Paid by the seller. On a paid order it can only go up (the difference is refunded).
    /// </summary>
    Task<ServiceResult> SetSellerDiscountAsync(int orderId, string sellerId, decimal? amount, decimal? percent, string? reason);
    Task<ServiceResult> DeliverItemAsync(int orderItemId, string sellerId);
    Task<ServiceResult> CancelItemBySellerAsync(int orderItemId, string sellerId);
    Task<ServiceResult> MarkPaidAsync(int orderId, string adminUser);
    /// <summary>Cancels a card/KHQR order that was never paid (payment time ran out).</summary>
    Task<ServiceResult> CancelUnpaidAsync(int orderId, string reason);
    /// <summary>Admin confirms the refund owed to the buyer was sent.</summary>
    Task<ServiceResult> MarkRefundedAsync(int orderId, string adminUser);
}

public class OrderService(ApplicationDbContext db, IOptions<StoreSettings> options, ICouponService coupons, IDeliveryService delivery, INotifier notifier,
    ILoyaltyService loyalty, ILogger<OrderService> logger, IStringLocalizer<SharedResource> L) : IOrderService
{
    private readonly StoreSettings settings = options.Value;

    public async Task<ServiceResult<Order>> PlaceOrderAsync(string buyerId, CheckoutViewModel input)
    {
        // Serializable + Product.RowVersion: two buyers can never both take the last unit.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var cart = await db.Carts
                .Include(c => c.Items).ThenInclude(i => i.Product!).ThenInclude(p => p.Seller)
                .Include(c => c.Items).ThenInclude(i => i.Product!).ThenInclude(p => p.Variants)
                .Include(c => c.Items).ThenInclude(i => i.Variant)
                .Include(c => c.Coupons)
                .FirstOrDefaultAsync(c => c.BuyerId == buyerId);
            if (cart is null || cart.Items.Count == 0) return ServiceResult<Order>.Fail(L["Your cart is empty."]);

            foreach (var item in cart.Items)
            {
                var p = item.Product!;
                if (!p.IsActive || p.Seller?.SellerStatus != SellerStatus.Approved)
                    return ServiceResult<Order>.Fail(L["\"{0}\" is no longer available. Please remove it from your cart.", p.ProductName]);
                if (p.Seller.ClosedUntilToday is { } back)
                    return ServiceResult<Order>.Fail(L["{0} is on holiday until {1}. You can order again from {2}.", p.Seller.StoreName ?? "", back.ToDate(), back.AddDays(1).ToDate()]);
                if (item.ProductVariantId is null && p.Variants.Count > 0)
                    return ServiceResult<Order>.Fail(L["Please choose an option for \"{0}\" in your cart.", p.ProductName]);
                if (item.Quantity > item.Available)
                    return ServiceResult<Order>.Fail(L["Only {0} of \"{1}\" left in stock. Please update your cart.", item.Available, LineName(item)]);
            }

            // Prices always come from the database, never from the browser.
            var lines = cart.Items.OrderBy(i => i.CartItemId).ToList();
            var subtotal = lines.Sum(i => i.UnitPrice * i.Quantity);

            // "Buy together" bundles: a discount the seller gives, spread over the lines of the set.
            var bundle = await BundleMath.QuoteAsync(db, lines.Select(i => new BundleLine(i.ProductVariantId is null ? i.ProductId : 0, i.UnitPrice, i.Quantity)).ToList());

            // Delivery: each seller ships separately and charges its own fee for the buyer's province.
            if (!Provinces.IsValid(input.Province)) return ServiceResult<Order>.Fail(L["Please choose your province or city."]);
            var deliveries = await delivery.QuoteAsync(input.Province, lines.GroupBy(i => i.Product!.SellerId)
                .Select(g => (g.Key, g.First().Product!.Seller?.StoreName, g.Sum(i => i.UnitPrice * i.Quantity - bundle.PerLine[lines.IndexOf(i)]))));
            if (deliveries.FirstOrDefault(d => d.NoDelivery) is { } no)
                return ServiceResult<Order>.Fail(L["{0} does not deliver to {1}.", no.StoreName ?? "", L[input.Province!]]);
            var deliveryFee = deliveries.Sum(d => d.Fee);

            // Coupons (one per store + one marketplace) are checked again here, inside the transaction, so usage limits hold under load.
            CartCouponQuote? quote = null;
            if (cart.Coupons.Count > 0)
            {
                quote = await coupons.QuoteAllAsync(buyerId, cart.Coupons.Select(c => (c.SellerId, c.Code)).ToList(),
                    lines.Select((i, k) => new CouponLine(i.ProductId, i.Product!.SellerId, i.UnitPrice * i.Quantity - bundle.PerLine[k])).ToList());
                if (quote.Errors.Count > 0)
                {
                    var (code, error) = quote.Errors.First().Value;
                    return ServiceResult<Order>.Fail(L["Coupon {0}: {1} Please remove it from your cart or try again.", code, error]);
                }
            }
            var discount = (quote?.Total ?? 0) + bundle.Total;

            // Loyalty points: a marketplace-paid discount on the items, spread over the lines. The balance is read inside
            // this serializable transaction, so the same points can't be spent twice by two checkouts at once.
            var pointsPlan = new PointsPlan(0, 0);
            var pointsPerLine = new int[lines.Count];
            var pointsDollars = new decimal[lines.Count];
            if (input.UsePoints)
            {
                pointsPlan = await loyalty.PlanAsync(await loyalty.BalanceAsync(buyerId), subtotal - discount);
                if (pointsPlan.Points > 0)
                {
                    var bases = lines.Select((i, k) => i.UnitPrice * i.Quantity - (quote?.Platform[k] ?? 0) - (quote?.Store[k] ?? 0) - bundle.PerLine[k]).ToList();
                    pointsDollars = LoyaltyService.Spread(pointsPlan.Dollars, bases);
                    pointsPerLine = LoyaltyService.Spread(pointsPlan.Points, bases);
                    discount += pointsPlan.Dollars;
                }
            }

            // A gift card pays first (the marketplace funds it, so the stores are paid in full); the rest is paid the usual way.
            // It is read inside this serializable transaction and carries a concurrency token, so a balance can't be spent twice.
            var total = subtotal - discount + deliveryFee;
            GiftCard? giftCard = null;
            var giftAmount = 0m;
            if (!string.IsNullOrWhiteSpace(input.GiftCardCode))
            {
                var (found, giftError) = await GiftCardCodes.FindUsableAsync(db, input.GiftCardCode, L);
                if (found is null) return ServiceResult<Order>.Fail(giftError!);
                giftCard = found;
                giftAmount = Math.Min(found.Balance, total);
            }

            // Commission is frozen per line when the order is placed.
            var sellerIds = lines.Select(i => i.Product!.SellerId).Distinct().ToList();
            var rates = await db.Users.Where(u => sellerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.CommissionPercent ?? settings.CommissionPercent);
            // VAT: only for stores that are VAT-registered, only while the marketplace has it switched on. The rate is frozen on each line.
            var vat = await db.MarketplaceSettings.AsNoTracking().FirstOrDefaultAsync() ?? new MarketplaceSetting();
            var vatStores = vat.VatEnabled ? (await db.Users.Where(u => sellerIds.Contains(u.Id) && u.VatRegistered).Select(u => u.Id).ToListAsync()).ToHashSet() : [];
            var order = new Order
            {
                OrderNumber = GenerateOrderNumber(),
                BuyerId = buyerId,
                RecipientName = input.RecipientName.Trim(),
                Phone = input.Phone.Trim(),
                ShippingAddress = input.ShippingAddress.Trim(),
                Province = input.Province,
                Notes = input.Notes?.Trim(),
                DeliverySlot = Enum.IsDefined(input.DeliverySlot) ? input.DeliverySlot : DeliverySlot.Any,
                Latitude = Geo.Clean(input.Latitude, input.Longitude).Lat,
                Longitude = Geo.Clean(input.Latitude, input.Longitude).Lng,
                Subtotal = subtotal,
                DeliveryFee = deliveryFee,
                DiscountAmount = discount,
                TotalAmount = total,
                GiftCard = giftCard,
                GiftCardAmount = giftAmount,
                Coupons = quote?.Applied.Select(a => new OrderCoupon { CouponId = a.Coupon.CouponId, Code = a.Coupon.Code, SellerId = a.Box, Amount = a.Amount }).ToList() ?? [],
                Items = lines.Select((i, k) =>
                {
                    var line = new OrderItem
                    {
                        ProductId = i.ProductId,
                        ProductName = LineName(i),
                        ProductVariantId = i.ProductVariantId,
                        VariantName = i.Variant?.Name,
                        SellerId = i.Product!.SellerId,
                        Quantity = i.Quantity,
                        UnitPrice = i.UnitPrice,
                        VatRate = vatStores.Contains(i.Product!.SellerId) ? vat.VatRatePercent : 0,
                        VatOnDelivery = vat.VatOnDelivery,
                        ShipFrom = i.Product!.IsPreOrder ? i.Product.PreOrderReleaseDate : null   // a pre-order: the seller may not ship before this day
                    };
                    line.ApplyMoney((quote?.Platform[k] ?? 0) + pointsDollars[k], (quote?.Store[k] ?? 0) + bundle.PerLine[k], rates.GetValueOrDefault(line.SellerId, settings.CommissionPercent));
                    line.BundleDiscount = bundle.PerLine[k];
                    line.BundleName = bundle.PerLine[k] > 0 ? bundle.NameOfLine[k] : null;
                    line.PointsUsed = pointsPerLine[k];
                    line.PointsDiscount = pointsDollars[k];
                    return line;
                }).ToList(),
                PointsUsed = pointsPlan.Points,
                PointsDiscount = pointsPlan.Dollars,
                Payment = new Payment
                {
                    PaymentMethod = input.PaymentMethod,
                    Amount = total - giftAmount,
                    ProviderReference = input.PaymentMethod == PaymentMethod.BankTransfer ? input.TransferReference?.Trim() : null
                }
            };
            if (giftCard is not null)
            {
                giftCard.Balance -= giftAmount;
                giftCard.Entries.Add(new GiftCardEntry { Kind = GiftCardEntryKind.Used, Amount = -giftAmount, BalanceAfter = giftCard.Balance, Order = order, Note = order.OrderNumber });
                if (order.Payment!.Amount == 0)
                {
                    // The gift card paid everything: nothing is left to collect.
                    order.Payment.PaymentMethod = PaymentMethod.GiftCard;
                    order.Payment.ProviderReference = null;
                    order.Payment.Status = PaymentStatus.Paid;
                    order.Payment.PaidAtUtc = DateTime.UtcNow;
                    order.Payment.ConfirmedBy = "Gift card";
                }
            }

            foreach (var d in deliveries)
                DeliveryService.Allocate(order.Items.Where(i => i.SellerId == d.SellerId).ToList(), d.Fee);
            // Remember the province for next time.
            var buyer = await db.Users.FirstAsync(u => u.Id == buyerId);
            buyer.Province = input.Province;

            foreach (var item in cart.Items)
            {
                item.Product!.Stock -= item.Quantity;
                if (item.Variant is not null) item.Variant.Stock -= item.Quantity;
            }
            db.Orders.Add(order);
            if (pointsPlan.Points > 0)
                db.PointsTransactions.Add(new PointsTransaction { UserId = buyerId, Points = -pointsPlan.Points, Reason = PointsReason.Redeemed, Order = order, Note = order.OrderNumber });
            db.CartItems.RemoveRange(cart.Items);
            db.CartCoupons.RemoveRange(cart.Coupons);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await notifier.OrderPlacedAsync(order.OrderId);
            return ServiceResult<Order>.Ok(order);
        }
        catch (DbUpdateConcurrencyException ex) when (ex.Entries.Any(e => e.Entity is GiftCard))
        {
            return ServiceResult<Order>.Fail(L["This gift card was just used somewhere else. Please check its balance and try again."]);
        }
        catch (Exception ex) when (ex is DbUpdateException or Microsoft.Data.SqlClient.SqlException)
        {
            logger.LogWarning(ex, "Checkout failed for buyer {BuyerId}", buyerId);
            return ServiceResult<Order>.Fail(L["Stock changed while you were checking out. Please review your cart and try again."]);
        }
    }

    public async Task<ServiceResult> CancelByBuyerAsync(int orderId, string buyerId, string? reason)
    {
        var order = await LoadAsync(o => o.OrderId == orderId && o.BuyerId == buyerId);
        if (order is null) return ServiceResult.Fail(L["Order not found."]);
        if (order.Status != OrderStatus.Pending)
            return ServiceResult.Fail(L["This order is already being processed and can no longer be cancelled. Please contact the seller."]);
        CancelOrder(order, string.IsNullOrWhiteSpace(reason) ? "Cancelled by buyer" : reason.Trim());
        return await SaveAndNotify(() => notifier.OrderCancelledAsync(order.OrderId));
    }

    public async Task<ServiceResult> CancelByAdminAsync(int orderId, string adminUser, string? reason)
    {
        var order = await LoadAsync(o => o.OrderId == orderId);
        if (order is null) return ServiceResult.Fail(L["Order not found."]);
        if (order.Status is OrderStatus.Delivered or OrderStatus.Cancelled)
            return ServiceResult.Fail(L["A {0} order cannot be cancelled.", order.Status.Localized(L)]);
        if (order.Items.Any(i => i.FulfilmentStatus == FulfilmentStatus.Delivered))
            return ServiceResult.Fail(L["Some items were already delivered, so the order cannot be cancelled."]);
        CancelOrder(order, string.IsNullOrWhiteSpace(reason) ? "Cancelled by the store team" : reason.Trim());
        return await SaveAndNotify(() => notifier.OrderCancelledAsync(order.OrderId));
    }

    public async Task<ServiceResult> CancelUnpaidAsync(int orderId, string reason)
    {
        var order = await LoadAsync(o => o.OrderId == orderId);
        if (order?.Payment is null) return ServiceResult.Fail(L["Order not found."]);
        if (order.Status != OrderStatus.Pending || order.Payment.Status != PaymentStatus.Pending || !order.Payment.IsOnline)
            return ServiceResult.Fail(L["This payment is not pending."]);
        CancelOrder(order, reason);
        return await SaveAndNotify(() => notifier.OrderCancelledAsync(order.OrderId));
    }

    public async Task<ServiceResult> MarkRefundedAsync(int orderId, string adminUser)
    {
        var order = await LoadAsync(o => o.OrderId == orderId);
        if (order?.Payment is null) return ServiceResult.Fail(L["Order not found."]);
        if (order.Payment.RefundDue <= 0) return ServiceResult.Fail(L["No refund is due for this order."]);
        // An automatic refund that is being sent right now must finish first, or the buyer could get the money twice.
        var refunds = await db.PaymentRefunds.Where(r => r.OrderId == orderId && (r.Status == RefundStatus.Sending || r.Status == RefundStatus.Failed)).ToListAsync();
        if (refunds.Any(r => r.Status == RefundStatus.Sending))
            return ServiceResult.Fail(L["A refund for this order is being sent. Please wait a moment."]);
        foreach (var r in refunds) r.Status = RefundStatus.Dismissed;   // the admin sent the money by hand
        order.Payment.RefundedAmount += order.Payment.RefundDue;
        order.Payment.RefundDue = 0;
        order.Payment.RefundedAtUtc = DateTime.UtcNow;
        logger.LogInformation("Refund for order {Order} marked as sent by {Admin}", order.OrderNumber, adminUser);
        return await SaveAsync();
    }

    public async Task<ServiceResult> ShipItemAsync(int orderItemId, string sellerId, string? trackingNumber, int? courierId = null, string? driverName = null, string? driverPhone = null)
    {
        var item = await LoadItemAsync(orderItemId, sellerId);
        if (item is null) return ServiceResult.Fail(L["Order item not found."]);
        if (item.FulfilmentStatus != FulfilmentStatus.Pending) return ServiceResult.Fail(L["Only pending items can be shipped."]);
        if (InActiveJob(item)) return ServiceResult.Fail(L["This item is with a marketplace driver. Cancel the driver request first, or let the driver deliver it."]);
        if (item.Order!.Payment is { IsOnline: true, Status: not PaymentStatus.Paid })
            return ServiceResult.Fail(L["This order is waiting for the buyer's online payment. Ship it once it is paid."]);
        if (item.IsWaitingForRelease)
            return ServiceResult.Fail(L["\"{0}\" is a pre-order. You can ship it from {1}.", item.ProductName, item.ShipFrom!.Value.ToDate()]);

        // Delivery company: required once the admin has set up couriers.
        Courier? courier = null;
        if (courierId is { } cid)
        {
            courier = await db.Couriers.FirstOrDefaultAsync(c => c.CourierId == cid && c.IsActive);
            if (courier is null) return ServiceResult.Fail(L["Please choose the delivery company."]);
        }
        else if (await db.Couriers.AnyAsync(c => c.IsActive)) return ServiceResult.Fail(L["Please choose the delivery company."]);
        driverName = string.IsNullOrWhiteSpace(driverName) ? null : driverName.Trim();
        driverPhone = string.IsNullOrWhiteSpace(driverPhone) ? null : driverPhone.Trim();
        if (courier?.IsOwnDelivery == true && driverPhone is null) return ServiceResult.Fail(L["Please enter the driver's phone number."]);
        if (driverName?.Length > 80 || driverPhone?.Length > 40 || trackingNumber?.Trim().Length > 100) return ServiceResult.Fail(L["Some delivery details are too long."]);

        item.FulfilmentStatus = FulfilmentStatus.Shipped;
        item.ShippedAtUtc = DateTime.UtcNow;
        item.TrackingNumber = string.IsNullOrWhiteSpace(trackingNumber) ? null : trackingNumber.Trim();
        item.CourierId = courier?.CourierId;
        item.CourierName = courier?.Name;
        item.DriverName = driverName;
        item.DriverPhone = driverPhone;
        Recalculate(item.Order!);
        return await SaveAndNotify(() => notifier.ItemShippedAsync(item.OrderItemId));
    }

    public async Task<ServiceResult> DeliverItemAsync(int orderItemId, string sellerId)
    {
        var item = await LoadItemAsync(orderItemId, sellerId);
        if (item is null) return ServiceResult.Fail(L["Order item not found."]);
        if (item.FulfilmentStatus != FulfilmentStatus.Shipped) return ServiceResult.Fail(L["Only shipped items can be marked as delivered."]);
        if (InActiveJob(item)) return ServiceResult.Fail(L["The driver marks this item as delivered with the buyer's code."]);
        item.FulfilmentStatus = FulfilmentStatus.Delivered;
        item.DeliveredAtUtc = DateTime.UtcNow;
        Recalculate(item.Order!);
        var delivered = item.Order!.Status == OrderStatus.Delivered;
        return await SaveAndNotify(() => delivered ? notifier.OrderDeliveredAsync(item.OrderId) : Task.CompletedTask);
    }

    /// <summary>Seller cannot fulfil a line (e.g. damaged stock): it is cancelled, restocked and removed from the total.</summary>
    public async Task<ServiceResult> CancelItemBySellerAsync(int orderItemId, string sellerId)
    {
        var item = await LoadItemAsync(orderItemId, sellerId);
        if (item is null) return ServiceResult.Fail(L["Order item not found."]);
        if (item.FulfilmentStatus != FulfilmentStatus.Pending) return ServiceResult.Fail(L["Only pending items can be cancelled."]);
        if (InActiveJob(item)) return ServiceResult.Fail(L["This item is with a marketplace driver. Cancel the driver request first, or let the driver deliver it."]);
        CancelItem(item);
        var order = item.Order!;
        var oldTotal = order.TotalAmount;
        var paid = order.Payment?.Status == PaymentStatus.Paid;
        var live = order.Items.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled).ToList();
        order.Subtotal = live.Sum(i => i.LineTotal);
        order.DiscountAmount = live.Sum(i => i.DiscountAmount);
        if (order.Province is null)
        {
            // Orders from before delivery by province: one marketplace fee, dropped when nothing is left.
            if (live.Count == 0) order.DeliveryFee = 0;
        }
        else
        {
            // Re-price this seller's delivery for what is left (the free-delivery amount may no longer be reached).
            var sellerLive = live.Where(i => i.SellerId == sellerId).ToList();
            var oldFee = order.Items.Where(i => i.SellerId == sellerId).Sum(i => i.DeliveryShare);
            var newFee = 0m;
            if (sellerLive.Count > 0)
            {
                var q = (await delivery.QuoteAsync(order.Province, [(sellerId, null, sellerLive.Sum(i => i.LineTotal))]))[0];
                newFee = q.NoDelivery ? oldFee : q.Fee;
            }
            if (paid) newFee = Math.Min(oldFee, newFee); // never charge a paid order more delivery
            item.SetDeliveryShare(0);
            DeliveryService.Allocate(sellerLive, newFee);
            order.DeliveryFee = live.Sum(i => i.DeliveryShare);
        }
        // The seller's own discount moves to their remaining items (never more than those items are worth).
        item.SetManualDiscount(0);
        if (order.SellerDiscounts.FirstOrDefault(d => d.SellerId == sellerId) is { } sd)
        {
            var remaining = live.Where(i => i.SellerId == sellerId).ToList();
            sd.Amount = SpreadManualDiscount(remaining, sd.Amount);
            if (remaining.Count == 0 || sd.Amount == 0) order.SellerDiscounts.Remove(sd);
        }
        order.DiscountAmount = live.Sum(i => i.DiscountAmount);
        order.TotalAmount = order.Subtotal - order.DiscountAmount + order.DeliveryFee;
        if (order.Payment is not null)
        {
            order.ApplyReduction(oldTotal - order.TotalAmount, item.ProductName);
            if (!paid && order.Payment.Status == PaymentStatus.Pending) ExpirePendingAttempts(order, "The order total changed");
        }
        Recalculate(order);
        return await SaveAndNotify(() => order.Status == OrderStatus.Cancelled ? notifier.OrderCancelledAsync(order.OrderId) : notifier.ItemCancelledAsync(item.OrderItemId));
    }

    public async Task<ServiceResult> MarkPaidAsync(int orderId, string adminUser)
    {
        var order = await LoadAsync(o => o.OrderId == orderId);
        if (order?.Payment is null) return ServiceResult.Fail(L["Order not found."]);
        if (order.Status == OrderStatus.Cancelled) return ServiceResult.Fail(L["This order is cancelled."]);
        if (order.Payment.Status != PaymentStatus.Pending) return ServiceResult.Fail(L["This payment is not pending."]);
        order.Payment.Status = PaymentStatus.Paid;
        order.Payment.PaidAtUtc = DateTime.UtcNow;
        order.Payment.ConfirmedBy = adminUser;
        return await SaveAndNotify(() => notifier.PaymentReceivedAsync(order.OrderId));
    }

    /// <summary>Order status follows its lines: all delivered → Delivered, all out → Shipped, some out → Processing.</summary>
    internal static void Recalculate(Order order)
    {
        var live = order.Items.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled).ToList();
        if (live.Count == 0)
        {
            order.Status = OrderStatus.Cancelled;
            order.CancelledAtUtc ??= DateTime.UtcNow;
            order.CancellationReason ??= "All items were cancelled by the seller";
            if (order.Payment is not null) order.Payment.Status = order.Payment.Status == PaymentStatus.Paid ? PaymentStatus.Refunded : PaymentStatus.Cancelled;
            return;
        }
        order.Status =
            live.All(i => i.FulfilmentStatus == FulfilmentStatus.Delivered) ? OrderStatus.Delivered :
            live.All(i => i.FulfilmentStatus is FulfilmentStatus.Shipped or FulfilmentStatus.Delivered) ? OrderStatus.Shipped :
            live.Any(i => i.FulfilmentStatus is FulfilmentStatus.Shipped or FulfilmentStatus.Delivered) ? OrderStatus.Processing :
            OrderStatus.Pending;

        // Cash on delivery is collected when the last item arrives.
        if (order.Status == OrderStatus.Delivered && order.Payment is { PaymentMethod: PaymentMethod.CashOnDelivery, Status: PaymentStatus.Pending })
        {
            order.Payment.Status = PaymentStatus.Paid;
            order.Payment.PaidAtUtc = DateTime.UtcNow;
            order.Payment.ConfirmedBy = "Collected on delivery";
        }
    }

    private static void CancelOrder(Order order, string reason)
    {
        foreach (var item in order.Items.Where(i => i.FulfilmentStatus is FulfilmentStatus.Pending or FulfilmentStatus.Shipped))
            CancelItem(item);
        order.Status = OrderStatus.Cancelled;
        order.CancelledAtUtc = DateTime.UtcNow;
        order.CancellationReason = reason;
        if (order.Payment is not null)
        {
            if (order.Payment.Status == PaymentStatus.Paid)
            {
                order.Payment.Status = PaymentStatus.Refunded;
                // What is still held for this order: the gift card gets its part back, the rest is refunded.
                order.Payment.RefundDue += order.TotalAmount - order.ReturnToGiftCard(order.TotalAmount, "Order " + order.OrderNumber + " cancelled");
            }
            else
            {
                order.Payment.Status = PaymentStatus.Cancelled;
                order.ReturnToGiftCard(order.GiftCardOutstanding, "Order " + order.OrderNumber + " cancelled");
            }
        }
        ExpirePendingAttempts(order, "The order was cancelled");
        foreach (var job in order.Jobs.Where(j => j.IsActive))
        {
            job.Status = JobStatus.Cancelled;   // the driver sees it disappear; no fee for a cancelled order
            job.CancelledAtUtc = DateTime.UtcNow;
            foreach (var i in order.Items.Where(i => i.DeliveryJobId == job.DeliveryJobId)) i.SetDriverFee(0);
        }
    }

    private static bool InActiveJob(OrderItem item) =>
        item.DeliveryJobId is { } jid && item.Order?.Jobs.Any(j => j.DeliveryJobId == jid && j.IsActive) == true;

    /// <summary>Unfinished card/KHQR attempts can't be used any more (amount changed or order cancelled).</summary>
    private static void ExpirePendingAttempts(Order order, string why)
    {
        foreach (var t in order.Transactions.Where(t => t.Status == TransactionStatus.Pending))
        {
            t.Status = TransactionStatus.Expired;
            t.LastMessage = why;
        }
    }

    private static void CancelItem(OrderItem item)
    {
        item.FulfilmentStatus = FulfilmentStatus.Cancelled;
        if (item.Product is not null) item.Product.Stock += item.Quantity; // return units to stock
        if (item.Variant is not null) item.Variant.Stock += item.Quantity;
    }

    /// <summary>"T-shirt (M / Red)": the option is kept in the order line's name, so every page and e-mail shows it.</summary>
    private static string LineName(CartItem i)
    {
        var name = i.Variant is null ? i.Product!.ProductName : $"{i.Product!.ProductName} ({i.Variant.Name})";
        return name.Length <= 250 ? name : name[..250];
    }

    private Task<Order?> LoadAsync(System.Linq.Expressions.Expression<Func<Order, bool>> predicate) =>
        db.Orders.Include(o => o.Items).ThenInclude(i => i.Product).Include(o => o.Items).ThenInclude(i => i.Variant).Include(o => o.Payment).Include(o => o.GiftCard).Include(o => o.Transactions).Include(o => o.SellerDiscounts).Include(o => o.Jobs).FirstOrDefaultAsync(predicate);

    private async Task<OrderItem?> LoadItemAsync(int orderItemId, string sellerId)
    {
        var item = await db.OrderItems.Include(i => i.Product).FirstOrDefaultAsync(i => i.OrderItemId == orderItemId && i.SellerId == sellerId);
        if (item is null) return null;
        // Load the whole order so its status can be recalculated from every line.
        await db.Orders.Include(o => o.Items).ThenInclude(i => i.Product).Include(o => o.Items).ThenInclude(i => i.Variant).Include(o => o.Payment).Include(o => o.GiftCard).Include(o => o.Transactions).Include(o => o.SellerDiscounts).Include(o => o.Jobs)
            .FirstAsync(o => o.OrderId == item.OrderId);
        if (item.Order!.Status == OrderStatus.Cancelled) return null;
        return item;
    }

    private async Task<ServiceResult> SaveAsync()
    {
        try
        {
            await db.SaveChangesAsync();
            return ServiceResult.Ok();
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceResult.Fail(L["The data was changed by someone else. Please reload and try again."]);
        }
    }

    public async Task<ServiceResult> SetSellerDiscountAsync(int orderId, string sellerId, decimal? amount, decimal? percent, string? reason)
    {
        reason = reason?.Trim();
        if (string.IsNullOrEmpty(reason)) return ServiceResult.Fail(L["Please write the reason for the discount."]);
        if (reason.Length > 300) return ServiceResult.Fail(L["The reason can be at most 300 characters."]);
        var order = await LoadAsync(o => o.OrderId == orderId && o.Items.Any(i => i.SellerId == sellerId));
        if (order?.Payment is null) return ServiceResult.Fail(L["Order not found."]);
        if (order.Status == OrderStatus.Cancelled) return ServiceResult.Fail(L["This order is cancelled."]);
        var mine = order.Items.Where(i => i.SellerId == sellerId && i.FulfilmentStatus != FulfilmentStatus.Cancelled).ToList();
        if (mine.Count == 0) return ServiceResult.Fail(L["Order item not found."]);
        if (mine.All(i => i.FulfilmentStatus == FulfilmentStatus.Delivered))
            return ServiceResult.Fail(L["A discount can only be given before your items are delivered."]);

        // What the seller's items are still worth after coupons: the most they can take off.
        var room = mine.Sum(i => i.LineTotal - i.PlatformDiscount - i.StoreDiscount);
        decimal wanted;
        if (percent is { } pc)
        {
            if (pc is < 0 or > 100) return ServiceResult.Fail(L["The percentage must be between 0 and 100."]);
            wanted = Math.Round(room * pc / 100m, 2, MidpointRounding.AwayFromZero);
        }
        else if (amount is { } a)
        {
            if (a < 0) return ServiceResult.Fail(L["The discount cannot be negative."]);
            wanted = Math.Round(a, 2);
        }
        else return ServiceResult.Fail(L["Please enter the discount amount or percentage."]);
        var max = Math.Round(room * settings.MaxSellerDiscountPercent / 100m, 2, MidpointRounding.ToZero);
        if (wanted > max) return ServiceResult.Fail(L["The discount can be at most {0} ({1}% of your items).", max.Money(), settings.MaxSellerDiscountPercent.ToString("0.##")]);

        var existing = order.SellerDiscounts.FirstOrDefault(d => d.SellerId == sellerId);
        var paid = order.Payment.Status == PaymentStatus.Paid;
        if (paid && wanted < (existing?.Amount ?? 0))
            return ServiceResult.Fail(L["The buyer has already paid, so the discount can only be increased."]);

        var oldTotal = order.TotalAmount;
        var given = SpreadManualDiscount(mine, wanted);
        if (given == 0)
        {
            if (existing is not null) order.SellerDiscounts.Remove(existing);
        }
        else if (existing is null)
            order.SellerDiscounts.Add(new OrderSellerDiscount { SellerId = sellerId, Amount = given, Percent = percent, Reason = reason });
        else
        {
            existing.Amount = given; existing.Percent = percent; existing.Reason = reason; existing.UpdatedAtUtc = DateTime.UtcNow;
        }
        var live = order.Items.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled).ToList();
        order.DiscountAmount = live.Sum(i => i.DiscountAmount);
        order.TotalAmount = order.Subtotal - order.DiscountAmount + order.DeliveryFee;
        order.ApplyReduction(oldTotal - order.TotalAmount, "Seller discount");
        if (!paid && order.Payment.Status == PaymentStatus.Pending) ExpirePendingAttempts(order, "The order total changed");   // cash on delivery: the buyer pays less
        logger.LogInformation("Seller {Seller} set a discount of {Amount} on order {Order}: {Reason}", sellerId, given, order.OrderNumber, reason);
        return await SaveAndNotify(() => notifier.SellerDiscountAsync(order.OrderId, sellerId));
    }

    /// <summary>Spreads a seller's discount over their items by value (capped at what each item is still worth). Returns the amount given.</summary>
    private static decimal SpreadManualDiscount(List<OrderItem> items, decimal amount)
    {
        var worth = items.Select(i => i.LineTotal - i.PlatformDiscount - i.StoreDiscount).ToList();
        var total = worth.Sum();
        amount = Math.Min(amount, total);
        var left = amount;
        for (var k = 0; k < items.Count; k++)
        {
            var share = k == items.Count - 1 || total == 0 ? left : Math.Round(amount * worth[k] / total, 2, MidpointRounding.AwayFromZero);
            share = Math.Min(Math.Min(share, left), worth[k]);
            items[k].SetManualDiscount(share);
            left -= share;
        }
        return amount - left;
    }

    private async Task<ServiceResult> SaveAndNotify(Func<Task> notify)
    {
        var result = await SaveAsync();
        if (result.Succeeded)
        {
            try { await notify(); }
            catch (Exception ex) { logger.LogError(ex, "Notification failed"); } // e-mail problems never undo an order change
        }
        return result;
    }

    internal static string GenerateOrderNumber() => $"OS{DateTime.UtcNow:yyMMdd}-{Random.Shared.Next(0, 1_000_000):D6}";
}
