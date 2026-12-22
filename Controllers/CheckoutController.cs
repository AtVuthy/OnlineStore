using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;
using OnlineStore.Services;
using OnlineStore.Services.Payments;

namespace OnlineStore.Controllers;

[Authorize(Roles = Roles.Buyer)]
public class CheckoutController(OnlineStore.Data.ApplicationDbContext db, ICartService cart, IOrderService orders, IPaymentService payments, UserManager<ApplicationUser> userManager,
    IOptions<StoreSettings> settings, IAddressService addresses, ILoyaltyService loyalty, IStringLocalizer<SharedResource> L) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        var model = new CheckoutViewModel
        {
            RecipientName = user.FullName, Phone = user.PhoneNumber ?? "", ShippingAddress = user.Address ?? "",
            Province = Provinces.IsValid(user.Province) ? user.Province : null,
            Cart = await cart.GetAsync(user.Id)
        };
        // Start from the buyer's default saved address when they have one.
        var saved = await addresses.ListAsync(user.Id);
        if ((saved.FirstOrDefault(a => a.IsDefault) ?? saved.FirstOrDefault()) is { } d)
        {
            model.RecipientName = d.RecipientName; model.Phone = d.Phone; model.ShippingAddress = d.ShippingAddress; model.Province = d.Province; model.Notes = d.Notes;
            model.Latitude = d.Latitude; model.Longitude = d.Longitude;
            model.Cart = await cart.GetAsync(user.Id, d.Province);
        }
        else model.SaveAddress = true;   // first order: offer to keep the address
        if (!model.Cart.CanCheckout)
        {
            TempData["Error"] = (string)(model.Cart.Lines.Count == 0 ? L["Your cart is empty."] : L["Please fix the items marked in your cart first."]);
            return RedirectToAction("Index", "Cart");
        }
        var methods = await SetViewData(model.Cart);
        await SetPointsAsync(model);
        if (methods.Count > 0 && !methods.Contains(model.PaymentMethod)) model.PaymentMethod = methods[0];
        return View(model);
    }

    /// <summary>Order summary re-priced for another province (checkout page, without reloading).</summary>
    [HttpGet]
    public async Task<IActionResult> Summary(string? province) =>
        PartialView("_CheckoutSummary", await cart.GetAsync(userManager.GetUserId(User)!, province));

    /// <summary>
    /// Payment methods for this cart: those every store in it takes (the admin allows them per store and sellers can
    /// switch some off), and for card/KHQR only when the payment provider is set up.
    /// </summary>
    private async Task<(List<PaymentMethod> Methods, bool StoresLimit)> MethodsFor(CartViewModel? c)
    {
        var online = payments.AvailableMethods().Select(m => m.Method).ToHashSet();
        var common = await StorePayments.CommonAsync(db, (c?.Lines ?? []).Select(l => l.Item.Product!.SellerId));
        var list = StorePayments.All.Where(m => common.Contains(m) && (m is not (PaymentMethod.Card or PaymentMethod.Khqr) || online.Contains(m))).ToList();
        return (list, common.Count < StorePayments.All.Length);
    }

    /// <summary>The buyer's points and what they can take off this cart.</summary>
    private async Task SetPointsAsync(CheckoutViewModel model)
    {
        model.PointsBalance = await loyalty.BalanceAsync(userManager.GetUserId(User)!);
        var plan = await loyalty.PlanAsync(model.PointsBalance, (model.Cart?.Subtotal ?? 0) - (model.Cart?.Discount ?? 0) - (model.Cart?.BundleDiscount ?? 0));
        model.PointsUsable = plan.Points;
        model.PointsValue = plan.Dollars;
    }

    private async Task<List<PaymentMethod>> SetViewData(CartViewModel? c)
    {
        ViewData["Addresses"] = await addresses.ListAsync(userManager.GetUserId(User)!);
        var (methods, storesLimit) = await MethodsFor(c);
        ViewData["Settings"] = settings.Value;
        ViewData["Methods"] = methods;
        ViewData["StoresLimit"] = storesLimit;
        return methods;
    }

    [HttpPost]
    public async Task<IActionResult> Index(CheckoutViewModel model)
    {
        var userId = userManager.GetUserId(User)!;
        if (model.PaymentMethod == PaymentMethod.BankTransfer && string.IsNullOrWhiteSpace(model.TransferReference))
            ModelState.AddModelError(nameof(model.TransferReference), L["Please enter the reference number of your bank transfer."]);
        if (model.Province is not null && !Provinces.IsValid(model.Province))
            ModelState.AddModelError(nameof(model.Province), L["Please choose your province or city."]);
        if (model.PaymentMethod is PaymentMethod.Card or PaymentMethod.Khqr && !payments.IsAvailable(model.PaymentMethod))
            ModelState.AddModelError(nameof(model.PaymentMethod), L["This payment method is not available right now."]);
        else if (!(await MethodsFor(await cart.GetAsync(userId, model.Province))).Methods.Contains(model.PaymentMethod))
            ModelState.AddModelError(nameof(model.PaymentMethod), L["The stores in your cart don't take this payment method. Please choose another one."]);

        if (ModelState.IsValid)
        {
            var result = await orders.PlaceOrderAsync(userId, model);
            if (result.Succeeded)
            {
                // Keeps a new address when asked; a new pin on a saved address is always remembered.
                await addresses.RememberAsync(userId, model, addIfNew: model.SaveAddress);
                if (result.Value!.Payment!.IsOnline)
                    return RedirectToAction("Index", "Pay", new { id = result.Value.OrderId });
                TempData["Success"] = (string)(L["Thank you! Order {0} has been placed.", result.Value.OrderNumber]);
                return RedirectToAction("Details", "Orders", new { id = result.Value.OrderId });
            }
            ModelState.AddModelError(string.Empty, result.Error!);
        }
        model.Cart = await cart.GetAsync(userId, model.Province);
        await SetViewData(model.Cart);
        await SetPointsAsync(model);
        return View(model);
    }
}
