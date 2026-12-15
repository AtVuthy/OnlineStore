using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Services.Payments;
using QRCoder;

namespace OnlineStore.Controllers;

public class PayViewModel
{
    public Order Order { get; set; } = null!;
    public List<(PaymentMethod Method, string Gateway)> Methods { get; set; } = [];
    public PaymentTransaction? Current { get; set; }
    public string? QrImage { get; set; }
    public DateTime DeadlineUtc { get; set; }
    public bool IsSimulator { get; set; }
}

/// <summary>Buyer pays a card/KHQR order. The order only becomes "Paid" after the gateway confirms it to the server.</summary>
[Authorize(Roles = Roles.Buyer)]
public class PayController(ApplicationDbContext db, IPaymentService payments, UserManager<ApplicationUser> userManager,
    IOptions<StoreSettings> store, IStringLocalizer<SharedResource> L) : Controller
{
    private string UserId => userManager.GetUserId(User)!;

    private string BaseUrl => !string.IsNullOrWhiteSpace(store.Value.PublicBaseUrl)
        ? store.Value.PublicBaseUrl.TrimEnd('/') : $"{Request.Scheme}://{Request.Host}{Request.PathBase}";

    public async Task<IActionResult> Index(int id)
    {
        var order = await db.Orders.AsNoTracking().Include(o => o.Payment).Include(o => o.Items).Include(o => o.Transactions)
            .FirstOrDefaultAsync(o => o.OrderId == id && o.BuyerId == UserId);
        if (order?.Payment is null) return NotFound();
        if (order.Status == OrderStatus.Cancelled || order.Payment.Status != PaymentStatus.Pending || !order.Payment.IsOnline)
            return RedirectToAction("Details", "Orders", new { id });

        var current = order.Transactions.Where(t => t.Status == TransactionStatus.Pending).MaxBy(t => t.CreatedAtUtc);
        // Only methods every store of the order takes (the method chosen at checkout always stays possible).
        var common = await StorePayments.CommonAsync(db, order.Items.Select(i => i.SellerId));
        var methods = payments.AvailableMethods().Where(m => common.Contains(m.Method) || m.Method == order.Payment.PaymentMethod).ToList();
        return View(new PayViewModel
        {
            Order = order,
            Methods = methods.Select(m => (m.Method, m.Gateway.DisplayName)).ToList(),
            Current = current,
            QrImage = current?.QrString is { } qr ? QrDataUri(qr) : null,
            DeadlineUtc = payments.DeadlineFor(order),
            IsSimulator = current?.Provider == "simulator"
        });
    }

    [HttpPost]
    public async Task<IActionResult> Start(int id, PaymentMethod method)
    {
        var order = await db.Orders.AsNoTracking().Where(o => o.OrderId == id && o.BuyerId == UserId)
            .Select(o => new { Chosen = o.Payment!.PaymentMethod, Sellers = o.Items.Select(i => i.SellerId).ToList() }).FirstOrDefaultAsync();
        if (order is null) return NotFound();
        if (method != order.Chosen && !(await StorePayments.CommonAsync(db, order.Sellers)).Contains(method))
        {
            TempData["Error"] = L["The stores in this order don't take this payment method."].Value;
            return RedirectToAction(nameof(Index), new { id });
        }
        var result = await payments.StartAsync(id, UserId, method, BaseUrl);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.Error;
            return RedirectToAction(nameof(Index), new { id });
        }
        var start = result.Value!.Start;
        if (start.FormFields is not null) return View("Redirect", start);  // auto-posts the signed form to the gateway
        if (start.Url is not null) return start.Url.StartsWith('/') ? LocalRedirect(start.Url) : Redirect(start.Url);
        return RedirectToAction(nameof(Index), new { id });                 // KHQR: shown on the pay page
    }

    /// <summary>Polled by the pay page. Asks the gateway (at most every few seconds) and tells the page when the order is paid.</summary>
    [HttpGet]
    public async Task<IActionResult> Status(string tranId)
    {
        var tx = await OwnTransaction(tranId);
        if (tx is null) return NotFound();
        tx = await payments.ConfirmAsync(tranId, "poll") ?? tx;
        var paid = await db.Payments.AnyAsync(p => p.OrderId == tx.OrderId && p.Status == PaymentStatus.Paid);
        return Json(new { status = tx.Status.ToString(), paid, url = Url.Action("Return", new { tranId }) });
    }

    /// <summary>The gateway sends the buyer back here. We check the real status with the gateway before showing anything.</summary>
    [HttpGet]
    public async Task<IActionResult> Return(string tranId)
    {
        var tx = await OwnTransaction(tranId);
        if (tx is null) return NotFound();
        tx = await payments.ConfirmAsync(tranId, "return") ?? tx;
        var order = await db.Orders.AsNoTracking().Include(o => o.Payment).FirstAsync(o => o.OrderId == tx.OrderId);
        if (order.Payment!.Status == PaymentStatus.Paid)
        {
            TempData["Success"] = L["Payment received. Thank you! Order {0} is confirmed.", order.OrderNumber].Value;
            return RedirectToAction("Details", "Orders", new { id = order.OrderId });
        }
        if (order.Status == OrderStatus.Cancelled) return RedirectToAction("Details", "Orders", new { id = order.OrderId });
        TempData[tx.Status == TransactionStatus.Declined ? "Error" : "Warning"] = tx.Status == TransactionStatus.Declined
            ? L["The payment was declined. Please try again or choose another method."].Value
            : L["We are still waiting for the payment confirmation. This page updates by itself."].Value;
        return RedirectToAction(nameof(Index), new { id = order.OrderId });
    }

    private Task<PaymentTransaction?> OwnTransaction(string tranId) =>
        db.PaymentTransactions.AsNoTracking().FirstOrDefaultAsync(t => t.TranId == tranId && t.Order!.BuyerId == UserId);

    internal static string QrDataUri(string text)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return "data:image/png;base64," + Convert.ToBase64String(new PngByteQRCode(data).GetGraphic(8));
    }
}

/// <summary>
/// Payment gateways call this URL (e.g. ABA PayWay "return_url"). The body is never trusted on its own: the service asks
/// the gateway's API for the real status before anything is marked as paid.
/// </summary>
[ApiController, AllowAnonymous, IgnoreAntiforgeryToken]
[Route("payments/webhook/{provider}")]
public class PaymentWebhookController(IPaymentService payments, ILogger<PaymentWebhookController> logger) : ControllerBase
{
    [HttpPost, RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Post(string provider)
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync();
        var result = await payments.HandleWebhookAsync(provider, body, Request.Headers, Request.ContentType);
        if (!result.Succeeded)
        {
            logger.LogWarning("Webhook from {Provider} refused: {Error}", provider, result.Error);
            return BadRequest(new { ok = false, error = result.Error });
        }
        return Ok(new { ok = true });
    }
}

/// <summary>Test-mode stand-in for a real gateway (Development only by default). No card data is collected.</summary>
[Authorize(Roles = Roles.Buyer)]
public class PaymentSimulatorController(ApplicationDbContext db, IPaymentService payments, IEnumerable<IPaymentGateway> gateways,
    UserManager<ApplicationUser> userManager) : Controller
{
    private bool Enabled => payments.AvailableMethods().Any(m => m.Gateway is SimulatorGateway);

    public async Task<IActionResult> Index(string id)
    {
        if (!Enabled) return NotFound();
        var tx = await db.PaymentTransactions.AsNoTracking().Include(t => t.Order)
            .FirstOrDefaultAsync(t => t.TranId == id && t.Provider == "simulator" && t.Order!.BuyerId == userManager.GetUserId(User));
        if (tx is null) return NotFound();
        ViewData["Qr"] = tx.QrString is null ? null : PayController.QrDataUri(tx.QrString);
        return View(tx);
    }

    [HttpPost]
    public async Task<IActionResult> Decide(string id, string decision)
    {
        if (!Enabled) return NotFound();
        var tx = await db.PaymentTransactions.FirstOrDefaultAsync(t => t.TranId == id && t.Provider == "simulator" && t.Order!.BuyerId == userManager.GetUserId(User));
        if (tx is null) return NotFound();
        if (tx.Status == TransactionStatus.Pending)
        {
            tx.SimulatorDecision = decision == "Approved" ? "Approved" : "Declined";
            await db.SaveChangesAsync();
            // Behave like a real gateway: send a signed webhook, which goes through the same checks as PayWay's.
            var sim = gateways.OfType<SimulatorGateway>().First();
            var body = System.Text.Json.JsonSerializer.Serialize(new { tranId = tx.TranId, status = tx.SimulatorDecision });
            await payments.HandleWebhookAsync("simulator", body, new HeaderDictionary { [SimulatorGateway.SignatureHeader] = sim.Sign(body) }, "application/json");
        }
        return RedirectToAction("Return", "Pay", new { tranId = id });
    }
}
