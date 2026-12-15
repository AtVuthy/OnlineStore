# How the sale price, map pin, staff roles and the round 10 features were added

All three features are now built into the project (round 9). This guide shows how, step by step, so you can follow the code or add similar features yourself. Where the final code differs from the first plan, a **"In the project"** note says what was done and why.

The three features:

- **A. Sale price with an end date** (easiest, about half a day)
- **B. Map pin for the delivery address** (about one day)
- **C. Staff roles for admins** (about one to two days)

Every feature follows the same seven steps used in all earlier rounds:

| Step | What you do |
|---|---|
| 1. Model | Add the new fields or classes in `Models/` |
| 2. Database | Register them in `Data/ApplicationDbContext.cs`, then create a migration |
| 3. Service | Put the business rules in `Services/` (never only in a controller or a page) |
| 4. Controller | Read the form, call the service, set `TempData["Success"]` or `TempData["Error"]` |
| 5. View | Change the `.cshtml` pages; give new buttons a `js-…` class so tests can find them |
| 6. Translate | Add every new English text to `Resources/km.json` and `Resources/zh-Hans.json` |
| 7. Test | Try it in the browser, then add a Playwright script under `tests/e2e/` |

Build after every few changes so mistakes show up early:

```bash
dotnet build
```

Create the migration after step 1–2 of each feature (pick your own name):

```bash
dotnet ef migrations add SalePrices
```

The database is updated automatically when the site starts (the app runs the migrations itself), so you don't need `dotnet ef database update`.

**Translations:** the site looks up the English text as the key. If you write `@L["Sale ends {0}"]` in a page, add `"Sale ends {0}": "…"` to both JSON files. A missing key just shows the English text, so nothing breaks, but the page is not translated.

### In the project: file list

| Feature | New files | Changed files |
|---|---|---|
| A. Sale price | – | `Models/Product.cs`, `Models/CartItem.cs`, `Services/CartService.cs`, `Services/WishlistService.cs`, `Controllers/ProductsController.cs`, `Controllers/HomeController.cs`, `Areas/Seller/Controllers/ProductsController.cs`, `Views/Shared/_ProductCard.cshtml`, `Views/Products/Details.cshtml`, `Views/Products/Index.cshtml`, `Views/Home/Index.cshtml`, `Views/Wishlist/Index.cshtml`, seller product form and list |
| B. Map pin | `Helpers/Geo.cs`, `Views/Shared/_MapPicker.cshtml`, `wwwroot/js/map-pin.js`, `wwwroot/lib/leaflet/`, `Areas/Seller/Views/Settings/Location.cshtml` | `Order`, `SavedAddress`, `ApplicationUser`, `DeliveryJob`, `OrderService`, `AddressService`, `JobService`, checkout, address form, order pages, driver jobs, `StoreSettings` |
| C. Staff roles | `Services/StaffAccess.cs`, `Services/TeamService.cs`, `Areas/Admin/Controllers/TeamController.cs`, `Areas/Admin/Views/Team/Index.cshtml` | `Models/Enums.cs`, `ApplicationUser`, `Program.cs`, every admin controller, `_Layout.cshtml`, `Notifier.cs`, `DbSeeder.cs` |

All three share one migration: `Data/Migrations/*_SalesStaffMapPins.cs`. The tests are in `tests/e2e/round9.js` (49 checks).

---

## A. Sale price with an end date

**What it does:** the seller enters a sale price and an end date. Until that date buyers pay the sale price and see the old price crossed out. After it, the normal price comes back by itself. Nobody has to switch it off.

**Key idea:** every price in the cart, checkout, coupons and orders comes from one property, `CartItem.UnitPrice` (in `Models/CartItem.cs`). If that property returns the sale price, the whole shop uses it.

### A1. Model: `Models/Product.cs`

Add three members under `Price`:

```csharp
/// <summary>Discounted price while the sale runs (null = no sale).</summary>
[Column(TypeName = "decimal(18,2)"), Display(Name = "Sale price ($)")]
public decimal? SalePrice { get; set; }

/// <summary>The sale stops at this moment (UTC).</summary>
[Display(Name = "Sale ends")]
public DateTime? SaleEndsAtUtc { get; set; }

/// <summary>True while the sale is running.</summary>
[NotMapped]
public bool OnSale => SalePrice is > 0 && SalePrice < Price && SaleEndsAtUtc > DateTime.UtcNow;

/// <summary>The price buyers pay right now.</summary>
[NotMapped]
public decimal CurrentPrice => OnSale ? SalePrice!.Value : Price;
```

### A2. Use the current price everywhere

1. `Models/CartItem.cs`: change

   ```csharp
   public decimal UnitPrice => Variant?.Price ?? Product!.Price;
   ```

   to

   ```csharp
   public decimal UnitPrice => Variant?.Price ?? Product!.CurrentPrice;
   ```

2. `Services/CartService.cs` (in `AddAsync`, about line 141): change `product.Price` to `product.CurrentPrice`.
3. `Services/WishlistService.cs` line 33: use `product.CurrentPrice` (the price-drop notice then also notices sales).
4. `Controllers/ProductsController.cs`:
   - Delivery fee (about line 87): `product.CurrentPrice`.
   - Price filter and sort (lines 35–43): `CurrentPrice` can't be turned into SQL, so write the rule out:

     ```csharp
     var now = DateTime.UtcNow;
     // price the buyer pays now, as SQL can read it
     query = query.Where(p => (p.SalePrice != null && p.SalePrice < p.Price && p.SaleEndsAtUtc > now ? p.SalePrice : p.Price) >= model.MinPrice);
     ```

     Do the same for `MaxPrice`, `"price"` and `"price_desc"`.

> **Options with their own price** (size/colour with a price set) keep that price. The sale only replaces the product's main price. If you want sales on options too, add a `SalePrice` to `ProductVariant` the same way.

Orders keep working without changes: `OrderService` copies `UnitPrice` into the order line when the order is placed, so an order made during the sale keeps the sale price forever.

### A3. Seller form

1. `Models/ViewModels/ManageViewModels.cs`, class `ProductFormViewModel`: add

   ```csharp
   [Range(typeof(decimal), "0.01", "999999999"), Display(Name = "Sale price ($)")]
   public decimal? SalePrice { get; set; }

   [DataType(DataType.Date), Display(Name = "Sale ends (last day)")]
   public DateOnly? SaleEndsOn { get; set; }
   ```

2. `Areas/Seller/Controllers/ProductsController.cs`:
   - In `Edit(int id)` (GET), fill them:

     ```csharp
     SalePrice = p.SalePrice,
     SaleEndsOn = p.SaleEndsAtUtc is { } end ? DateOnly.FromDateTime(end.ToLocalTime().AddDays(-1)) : null,
     ```

   - In `Map(...)`, save them. The sale ends at midnight after the last day:

     ```csharp
     p.SalePrice = m.SalePrice is { } sp ? Math.Round(sp, 2) : null;
     p.SaleEndsAtUtc = m.SaleEndsOn is { } d ? d.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime() : null;
     ```

   - In `Create` and `Edit` (POST), before `ModelState.IsValid`, check the rules:

     ```csharp
     if (input.SalePrice is { } s)
     {
         if (s >= input.Price) ModelState.AddModelError(nameof(input.SalePrice), L["The sale price must be lower than the price."]);
         if (input.SaleEndsOn is null) ModelState.AddModelError(nameof(input.SaleEndsOn), L["Please choose the last day of the sale."]);
         else if (input.SaleEndsOn < DateOnly.FromDateTime(DateTime.Now)) ModelState.AddModelError(nameof(input.SaleEndsOn), L["The last day can't be in the past."]);
         else if (input.SaleEndsOn > DateOnly.FromDateTime(DateTime.Now.AddDays(90))) ModelState.AddModelError(nameof(input.SaleEndsOn), L["A sale can last at most 90 days."]);
     }
     ```

3. `Areas/Seller/Views/Products/Form.cshtml`: after the Price field, add

   ```html
   <div class="col-md-4"><label asp-for="SalePrice" class="form-label"></label><input asp-for="SalePrice" class="form-control js-sale-price" step="0.01" min="0.01" /><span asp-validation-for="SalePrice" class="text-danger small"></span></div>
   <div class="col-md-4"><label asp-for="SaleEndsOn" class="form-label"></label><input asp-for="SaleEndsOn" class="form-control js-sale-ends" /><span asp-validation-for="SaleEndsOn" class="text-danger small"></span></div>
   ```

4. `Areas/Seller/Views/Products/Index.cshtml`: under the price, show a badge when `p.OnSale`:

   ```html
   @if (p.OnSale) { <div class="small text-danger js-on-sale">@L["Sale {0} until {1}", p.SalePrice!.Value.Money(), p.SaleEndsAtUtc!.Value.ToLocalTime().AddDays(-1).ToDate()]</div> }
   ```

### A4. Buyer pages

1. `Views/Shared/_ProductCard.cshtml` (line 21): show the old price crossed out.

   ```html
   @if (Model.OnSale)
   {
       <span class="fs-5 fw-bold text-danger js-sale">@Model.CurrentPrice.Money()</span>
       <s class="text-muted small ms-1">@Model.Price.Money()</s>
       <span class="badge text-bg-danger ms-1">-@(Math.Round(100 - Model.CurrentPrice * 100 / Model.Price))%</span>
   }
   else
   {
       <span class="fs-5 fw-bold text-primary">@Model.Price.Money()</span>
   }
   ```

2. `Views/Products/Details.cshtml`:
   - Lines 8 and 56: replace `p.Price` with `p.CurrentPrice` in the price list and in `OgPrice` (so Facebook/Telegram previews show the sale price).
   - Under the big price, add a countdown line:

     ```html
     @if (p.OnSale) { <div class="text-danger js-sale-ends"><s class="text-muted">@p.Price.Money()</s> · @L["Sale ends {0}", p.SaleEndsAtUtc!.Value.ToLocalTime().ToDateTime()]</div> }
     ```

3. Optional: on `Views/Home/Index.cshtml` add an "On sale now" row, using `db.Products.Where(p => p.IsActive && p.SalePrice < p.Price && p.SaleEndsAtUtc > now)`.

> **In the project:** the checks live in one method, `CheckSale(...)`, called at the start of both `Create` and `Edit`. It also refuses a last day without a sale price. `Product` got a third helper, `SalePercent`, used for the "-21%" badge. There is also an **On sale** filter on the catalogue (`ProductSearchViewModel.OnSale`) and a **Deals – on sale now** row on the home page (`HomeController`). The demo data puts the Laptop Backpack on sale for a week.

### A5. Database, translate, test

```bash
dotnet ef migrations add SalePrices
```

Add the new texts to both JSON files: "Sale price ($)", "Sale ends (last day)", "Sale ends {0}", "Sale {0} until {1}", "The sale price must be lower than the price.", "Please choose the last day of the sale.", "The last day can't be in the past.", "A sale can last at most 90 days.".

**Check by hand:**

1. As the seller, give product 2 a sale price of $19.99 ending tomorrow.
2. As the buyer, check the product list and page: red price, crossed-out old price, "-18%".
3. Add it to the cart. The cart and checkout show $19.99, and the order keeps $19.99.
4. Set the end in the past directly in the database:

   ```sql
   UPDATE Products SET SaleEndsAtUtc = DATEADD(minute,-1,SYSUTCDATETIME()) WHERE ProductId=2
   ```

   Reload the page: the normal price is back, and the cart shows the "price changed" notice.
5. A sale price higher than the price, or a past date, is refused with a message.

---

## B. Map pin for the delivery address

**What it does:** at checkout the buyer can drop a pin on a map or press "Use my location". The seller and driver get **Open in Google Maps** and **Directions** buttons. Sellers can pin their store too, so the driver gets directions for the pickup as well.

**Tools:** the map uses **Leaflet** (free) with **OpenStreetMap** tiles. No API key and no cost. The buttons open Google Maps with a normal link, which also needs no key.

### B1. Models

1. `Models/Order.cs`: add

   ```csharp
   [Column(TypeName = "decimal(9,6)")] public decimal? Latitude { get; set; }
   [Column(TypeName = "decimal(9,6)")] public decimal? Longitude { get; set; }
   ```

2. Add the same two fields to `Models/SavedAddress.cs` (so a saved address remembers its pin) and to `Models/ApplicationUser.cs` (the seller's store location).
3. `Models/ViewModels/ShopViewModels.cs`, class `CheckoutViewModel`: add

   ```csharp
   [Range(-90, 90)] public decimal? Latitude { get; set; }
   [Range(-180, 180)] public decimal? Longitude { get; set; }
   ```

4. Add a small helper, `Helpers/Geo.cs`:

   ```csharp
   public static string? MapUrl(decimal? lat, decimal? lng) => lat is null || lng is null ? null
       : $"https://www.google.com/maps/search/?api=1&query={lat.Value.ToString(CultureInfo.InvariantCulture)},{lng.Value.ToString(CultureInfo.InvariantCulture)}";
   public static string? DirectionsUrl(decimal? lat, decimal? lng) => lat is null || lng is null ? null
       : $"https://www.google.com/maps/dir/?api=1&destination={lat.Value.ToString(CultureInfo.InvariantCulture)},{lng.Value.ToString(CultureInfo.InvariantCulture)}";
   ```

   Always use `InvariantCulture`: in Khmer or Chinese a number might otherwise be written with a different decimal sign and the link breaks.

> **In the project:**
> - The helper is its own file, `Helpers/Geo.cs`, with `InCambodia`, `Clean` (rounds to 6 decimals, or gives two nulls), `MapUrl` and `DirectionsUrl`.
> - The seller's fields are called `StoreLatitude` / `StoreLongitude`.
> - `DeliveryJob` got `PickupLatitude` / `PickupLongitude`, copied from the store when the job is made, the same way as `PickupAddress`.

### B2. Save the pin with the order

1. `Services/OrderService.cs`, where `new Order { … }` is built: add

   ```csharp
   Latitude = InCambodia(input.Latitude, input.Longitude) ? Math.Round(input.Latitude!.Value, 6) : null,
   Longitude = InCambodia(input.Latitude, input.Longitude) ? Math.Round(input.Longitude!.Value, 6) : null,
   ```

   With a small check that refuses pins far outside the country (a typing mistake or a fake value):

   ```csharp
   private static bool InCambodia(decimal? lat, decimal? lng) => lat is >= 9.5m and <= 14.8m && lng is >= 102.2m and <= 107.8m;
   ```

2. `Services/AddressService.cs`: copy `Latitude` and `Longitude` in `SaveAsync` and in `RememberAsync`.

### B3. Checkout map

1. `Views/Checkout/Index.cshtml`: inside the delivery card, after the address field, add

   ```html
   <div class="col-12">
       <label class="form-label">@L["Pin your location (optional)"]</label>
       <div id="pinMap" class="rounded border" style="height:260px"></div>
       <div class="d-flex gap-2 mt-2">
           <button type="button" class="btn btn-sm btn-outline-primary js-locate"><i class="bi bi-crosshair"></i> @L["Use my location"]</button>
           <button type="button" class="btn btn-sm btn-outline-secondary js-pin-clear">@L["Remove pin"]</button>
       </div>
       <div class="form-text">@L["Tap the map to move the pin. It helps the driver find you."]</div>
       <input type="hidden" asp-for="Latitude" class="js-lat" />
       <input type="hidden" asp-for="Longitude" class="js-lng" />
   </div>
   ```

2. In the same page, at the top of `@section Scripts`, load Leaflet (exact version, from cdnjs):

   ```html
   <link rel="stylesheet" href="https://cdnjs.cloudflare.com/ajax/libs/leaflet/1.9.4/leaflet.min.css" />
   <script src="https://cdnjs.cloudflare.com/ajax/libs/leaflet/1.9.4/leaflet.min.js"></script>
   ```

   For an offline-safe copy, download those two files into `wwwroot/lib/leaflet/` and link them from there, like Chart.js.

3. Add the map script:

   ```js
   const lat = document.querySelector(".js-lat"), lng = document.querySelector(".js-lng");
   const start = lat.value ? [+lat.value, +lng.value] : [11.5564, 104.9282];     // Phnom Penh
   const map = L.map("pinMap").setView(start, lat.value ? 16 : 12);
   L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", { maxZoom: 19, attribution: "© OpenStreetMap" }).addTo(map);
   let pin = lat.value ? L.marker(start, { draggable: true }).addTo(map) : null;
   const put = ll => {
       if (!pin) { pin = L.marker(ll, { draggable: true }).addTo(map); pin.on("dragend", () => put(pin.getLatLng())); }
       pin.setLatLng(ll); lat.value = ll.lat.toFixed(6); lng.value = ll.lng.toFixed(6);
   };
   pin?.on("dragend", () => put(pin.getLatLng()));
   map.on("click", e => put(e.latlng));
   document.querySelector(".js-locate").onclick = () => navigator.geolocation?.getCurrentPosition(
       p => { const ll = L.latLng(p.coords.latitude, p.coords.longitude); put(ll); map.setView(ll, 17); },
       () => alert("@L["We could not read your location. Please tap the map instead."]"));
   document.querySelector(".js-pin-clear").onclick = () => { pin?.remove(); pin = null; lat.value = lng.value = ""; };
   ```

4. Saved-address buttons: add `data-lat="@a.Latitude"` and `data-lng="@a.Longitude"` to `.js-address-pick`. In the existing "picked" script, call `put(L.latLng(…))` when they have a value; otherwise clear the pin.

> "Use my location" only works on **HTTPS** (or on `localhost`). Browsers block it on plain `http://`.

> **In the project:** instead of copying the map code into each page, there is one shared piece.
> - `Views/Shared/_MapPicker.cshtml` (the map, the buttons and the two hidden fields) is used by checkout, the address form and the seller's store location page:
>
>   ```cshtml
>   <partial name="_MapPicker" model="@(new MapPickerModel(L["Pin your location (optional)"], L["Tap the map…"], Model.Latitude, Model.Longitude))" />
>   ```
>
> - `wwwroot/js/map-pin.js` runs every picker on the page. Other scripts move the pin with `element.mapPin.set(lat, lng)` or `element.mapPin.clear()`; the saved-address buttons at checkout use this.
> - Leaflet is copied into `wwwroot/lib/leaflet` (no CDN). The map picture address is a setting, `Store:MapTileUrl`.
> - A new pin on a saved address is remembered even when "Save this address" is not ticked: `RememberAsync(..., addIfNew: false)`.

### B4. Show the pin to the seller, driver and buyer

1. `Areas/Seller/Views/Orders/Details.cshtml` and `Views/Shared/_OrderSummary.cshtml`, under the address:

   ```html
   @if (Geo.MapUrl(Model.Latitude, Model.Longitude) is { } map)
   {
       <a class="btn btn-sm btn-outline-primary mt-2 js-map-link" href="@map" target="_blank" rel="noopener"><i class="bi bi-geo-alt-fill"></i> @L["Open in Google Maps"]</a>
   }
   ```

2. `Areas/Driver/Views/Jobs/Index.cshtml`, in the accepted-job card:
   - Next to "Deliver to", add a **Directions** button with `DirectionsUrl(o.Latitude, o.Longitude)`.
   - Next to "Pick up at", add one with the seller's `Latitude`/`Longitude`. Add `.Include(j => j.Seller)` where the driver's jobs are loaded in `Services/JobService.cs` if it isn't there.
3. Seller store location:
   - Add a small map (same script as B3) on the seller settings page `Areas/Seller/Views/Settings/…`.
   - Save `Latitude`/`Longitude` on the seller's `ApplicationUser` in `Areas/Seller/Controllers/SettingsController.cs`.

### B5. Database, translate, test

```bash
dotnet ef migrations add MapPins
```

Translate: "Pin your location (optional)", "Use my location", "Remove pin", "Tap the map to move the pin. It helps the driver find you.", "We could not read your location. Please tap the map instead.", "Open in Google Maps", "Directions".

**Check by hand:**

1. Tap the map at checkout and place the order. The `Orders` table has the numbers.
2. The seller and driver see the buttons, and the link opens the right spot.
3. Change the hidden field to `48.85` (Paris) in the browser tools and order: no pin is saved.
4. An order without a pin still works and shows no button.

---

## C. Staff roles for admins

**What it does:** today there is one kind of admin who can do everything. After this change:

- **Full admin:** everything, and only they can manage the team.
- **Support:** support chat, chats, customers, drivers, sellers (view), returns, reported products.
- **Finance:** orders, refunds, payouts, driver cash, exports, coupons.
- **Catalogue:** products, categories, reviews, reported products, delivery fees and companies.

A staff member can have more than one area (for example Support + Finance).

**Key idea:** keep everyone in the existing `Admin` role. Two-step login, admin e-mails and the Admin menu then keep working unchanged. Add a list of **areas** per person and check them with ASP.NET Core **policies**.

### C1. Model

1. `Models/Enums.cs`: add

   ```csharp
   [Flags]
   public enum StaffArea
   {
       None = 0,
       Support = 1,
       Finance = 2,
       Catalogue = 4
   }

   public static class StaffPolicies
   {
       public const string FullAdmin = "FullAdmin";
       public const string Support = "Staff.Support";
       public const string Finance = "Staff.Finance";
       public const string Catalogue = "Staff.Catalogue";
   }
   ```

2. `Models/ApplicationUser.cs`: add

   ```csharp
   /// <summary>Only for admins: null = full admin; otherwise the areas this staff member may use.</summary>
   public StaffArea? StaffAreas { get; set; }
   ```

   `null` means **full admin**, so your existing admin account stays a full admin after the migration.

### C2. Check the areas on every request (not from the login cookie)

> **In the project, this changed from the first plan, and it matters for security.** The first plan put the areas in the login cookie (a claim). Testing showed the problem: a cookie is made at login and can be up to 30 minutes old, so a **removed** staff member kept their old access until it ran out. Worse, removing someone cleared their areas to *null*, which means "full admin", so they briefly had **more** access.

The fix, in `Services/StaffAccess.cs`, is an **authorization handler** that reads the database on each request (one small query, kept for the rest of that request):

```csharp
public class StaffAuthorizationHandler(IHttpContextAccessor http, ApplicationDbContext db) : AuthorizationHandler<StaffRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, StaffRequirement req)
    {
        // Still in the Admin role in the database, and not locked?
        var m = await db.Users.Where(u => u.Id == id && !(u.LockoutEnd != null && u.LockoutEnd > now)
                    && db.UserRoles.Any(ur => ur.UserId == u.Id && adminRole.Contains(ur.RoleId)))
                .Select(u => new Member(u.StaffAreas)).FirstOrDefaultAsync();
        if (m is null) return;                                   // not on the team any more
        var full = m.Areas is null;
        if (req.AnyMember || (req.FullOnly ? full : full || (m.Areas!.Value & req.Area) != 0)) context.Succeed(req);
    }
}
```

Two more safety steps:
- On removal, `StaffAreas` is set to `None`, never `null`.
- In `Program.cs`, the security-stamp check runs every 5 minutes instead of 30 (`SecurityStampValidatorOptions.ValidationInterval`), so locked accounts are signed out sooner everywhere.

Because it reads the database, a change on the Team page works **at once**. Nobody needs to log out and in again.

### C3. Policies in `Program.cs`

```csharp
builder.Services.AddAuthorization(o => o.AddStaffPolicies());
builder.Services.AddScoped<IAuthorizationHandler, StaffAuthorizationHandler>();
```

`AddStaffPolicies()` (in `StaffAccess.cs`) creates the policies:

| Policy | Who passes |
|---|---|
| `Staff.AnyMember` | any active team member (used on the Dashboard) |
| `Staff.FullAdmin` | full admins only |
| `Staff.Support`, `Staff.Finance`, `Staff.Catalogue` | full admins, and staff with that area |
| `Staff.Moderation` | Support **or** Catalogue (reported products) |
| `Staff.People` | Support **or** Finance (seller, customer and driver pages) |

"Or" works because the requirement checks for *any* overlap between the person's areas and the policy's areas.

### C4. Lock each admin page

Every file in `Areas/Admin/Controllers/` has `[Area("Admin"), Authorize(Roles = Roles.Admin)]`. Keep the role and **add** a policy line under it:

| Controller | Add |
|---|---|
| DashboardController | nothing (every staff member sees the dashboard) |
| SupportController, ConversationsController, ReturnsController | `[Authorize(Policy = StaffPolicies.Support)]` |
| OrdersController, PayoutsController, CouponsController | `[Authorize(Policy = StaffPolicies.Finance)]` |
| ProductsController, CategoriesController, ReviewsController, DeliveryController, CouriersController | `[Authorize(Policy = StaffPolicies.Catalogue)]` |
| ReportsController | Support **or** Catalogue (see below) |
| DriversController | Support for viewing; the cash and approval actions Finance / full admin |
| UsersController | Support for the lists and details; `SetCommission`, `SetStoreRules`, `SetSellerStatus`, `ToggleLock`, `ResetTwoFactor` → `[Authorize(Policy = StaffPolicies.FullAdmin)]` on those actions |
| SettingsController | `[Authorize(Policy = StaffPolicies.FullAdmin)]` |

Two `[Authorize]` lines on the same class must **both** pass. For "Support **or** Catalogue", make one extra policy:

```csharp
o.AddPolicy("Staff.Moderation", p => p.RequireAssertion(c => Has(c.User, StaffArea.Support) || Has(c.User, StaffArea.Catalogue)));
```

A staff member who opens a page they don't have gets the existing "Access denied" page.

> **In the project:** the Dashboard has `Staff.AnyMember`; Users and Drivers have `Staff.People` on the class. Some actions also have their own policy:
> - Approving or suspending stores and drivers, locking accounts and confirming e-mails: Support.
> - Commission and driver cash: Finance.
> - Store rules and two-step reset: full admin.

### C5. Hide menu items they can't use

In `Views/Shared/_Layout.cshtml`, inject the authorization service at the top:

```cshtml
@inject Microsoft.AspNetCore.Authorization.IAuthorizationService Auth
```

In the `@{ … }` block:

```csharp
var canSupport = isAdmin && (await Auth.AuthorizeAsync(User, StaffPolicies.Support)).Succeeded;
var canFinance = isAdmin && (await Auth.AuthorizeAsync(User, StaffPolicies.Finance)).Succeeded;
var canCatalogue = isAdmin && (await Auth.AuthorizeAsync(User, StaffPolicies.Catalogue)).Succeeded;
var isFullAdmin = isAdmin && (await Auth.AuthorizeAsync(User, StaffPolicies.FullAdmin)).Succeeded;
```

Then wrap each Admin menu `<li>` in the matching `@if (canFinance) { … }`. Also wrap the support badge: only count `supportUnread` when `canSupport`.

> Hiding the menu is only for comfort. The real protection is the policy on the controller (C4). Always do C4.

### C6. "Team" page for full admins

1. New `Areas/Admin/Controllers/TeamController.cs` with `[Area("Admin"), Authorize(Roles = Roles.Admin), Authorize(Policy = StaffPolicies.FullAdmin)]`:
   - `Index()`: list everyone in the Admin role: `await userManager.GetUsersInRoleAsync(Roles.Admin)`.
   - `Add(string email, string fullName, StaffArea areas)`: create the user with `userManager.CreateAsync(user)` and **no password**, add the `Admin` role, set `StaffAreas = areas`, and e-mail them a "set your password" link. Reuse the forgot-password link code in `AccountController` (`GeneratePasswordResetTokenAsync`).
   - `SetAccess(string id, bool full, List<StaffArea> areas)`: save `StaffAreas = full ? null : areas`. It works at once, because access is read from the database (C2).
   - `Remove(string id)`: take away the Admin role (`RemoveFromRoleAsync`).
2. **Safety rules** (put them in a small `Services/TeamService.cs`, not in the controller):
   - You can't change or remove **yourself** (no locking yourself out).
   - There must always be **at least one full admin** left. Before making someone not full, or removing them, count the full admins:

     ```csharp
     var full = (await userManager.GetUsersInRoleAsync(Roles.Admin)).Count(u => u.StaffAreas is null);
     ```

   - A staff member with no area at all can only see the dashboard; the page should warn about that.
3. `Areas/Admin/Views/Team/Index.cshtml`:
   - A table of name, e-mail, areas (badges) and two-step login on/off.
   - A form per row with three checkboxes (Support / Finance / Catalogue), a "Full admin" checkbox and a Save button.
   - An "Add staff member" form at the bottom.

   In the form, the checkboxes post as `areas` several times. Read them as `List<StaffArea> areas` and combine:

   ```csharp
   var combined = areas.Aggregate(StaffArea.None, (a, b) => a | b);
   ```

4. Add "Team" to the Admin menu inside `@if (isFullAdmin)`.

> **In the project:** the menu entry is called **Team & access**.

> **In the project:**
> - The rules are in `Services/TeamService.cs`.
> - New staff get the e-mail "You were added to the … team" (`Notifier.StaffInviteAsync`), with a link to the normal reset-password page. **Send password link** sends a new one.
> - **Remove** also locks the account.
> - The demo data adds `support@onlinestore.local` / `Staff@12345` with the Support area.

### C7. Optional, but recommended

- **Activity log:** this is the natural next step once several people share the admin work. Add a table `AdminActions` (who, when, what, which order/product) and write one row in each admin service action: refund, hide product, payout, settings.
- **Admin e-mails (done in the project):** support messages and disputed returns now go to full admins and Support staff only, using `db.AdminsFor(StaffArea.Support)`. Before, `Services/Notifier.cs` sent some notices to *every* admin. Use the same helper for any new admin notice.

### C8. Database, translate, test

```bash
dotnet ef migrations add StaffRoles
```

Translate: "Team", "Support", "Finance", "Catalogue", "Full admin", "Add staff member", "You can't change your own access.", "There must always be at least one full admin.", and so on.

**Check by hand:**

1. As the existing admin, open **Team** and add a staff member with only **Finance**. They get the set-password e-mail.
2. Log in as them and set up two-step login (it's still required for admins). The menu shows only the Finance items.
3. Open `/Admin/Products` by typing the address: "Access denied".
4. As the full admin, add **Catalogue** to them. After they log in again, `/Admin/Products` opens.
5. Try to make yourself not a full admin: refused. Try to remove the last full admin: refused.

---

## D. Round 10 in short: which files do what

All four were added in one database migration, `Data/Migrations/*_ActivityBannersSearchLoyalty.cs`. To build them by hand, follow the same order: model → DbContext → migration → service → controller → view → menu link → translations → test.

**Activity log**
1. `Models/AdminAction.cs`: one row per change (who, when, page, button, record, message, values sent, refused or not).
2. `Services/ActivityLog.cs`: `ActivityLogFilter`, a global MVC filter. After every POST in the Admin area it reads `TempData["Success"/"Error"]` with `Peek` (so the message still shows) and saves a row in a separate scope. Form fields whose names contain "password", "token", "secret" or `__` are skipped. `[SkipActivityLog]` leaves a controller out (used on the support chat).
3. `Program.cs`: `options.Filters.Add<ActivityLogFilter>()`.
4. `Areas/Admin/Controllers/ActivityController.cs` + `Areas/Admin/Views/Activity/Index.cshtml`: list with filters, `FullAdmin` policy. Menu link in `Views/Shared/_Layout.cshtml`.

**Banners and flash sales**
1. `Models/Banner.cs` holds `Banner` and `FlashSale`. `Product` gets `SaleStartsAtUtc` and `FlashSaleId`.
2. Every "is on sale" check now also needs `SaleStartsAtUtc` to have passed: `Product.OnSale`, and the SQL versions in `ProductsController` and `HomeController`.
3. `Services/FlashSaleService.cs`: save/delete a campaign, join/leave. `Apply()` copies the campaign's price, start and end onto a product.
4. Admin pages: `Areas/Admin/Controllers/BannersController.cs` and `FlashSalesController.cs` with their views. Seller page: `Areas/Seller/Controllers/FlashSalesController.cs`. The seller product form locks its own sale fields while a product is in a campaign.
5. Buyer side: `Views/Home/Index.cshtml` (Bootstrap carousel + flash strip), `Views/Products/Index.cshtml` (sale page header), and the countdown script in `wwwroot/js/site.js` (any element with `data-countdown="ISO time"`).
6. `Notifier.FlashSaleAnnouncedAsync` (+ the pass-through in `Hubs/LiveHub.cs`) e-mails the stores.

**Search**
1. `Services/SearchService.cs`: `Match()` adds one `Where` per word (AND), `DidYouMeanAsync()` compares words with a 10-minute cached word list using edit distance, `SuggestAsync()` feeds the dropdown, `AlsoBoughtAsync()` groups order lines of the same orders.
2. `ProductsController`: `Suggest` (JSON), the corrected search in `Index`, and "Customers also bought" in `Details`.
3. Navbar form in `_Layout.cshtml` + section 13 of `site.js` (debounced fetch, arrow keys, text escaped before it is shown).

**Loyalty points and invites**
1. `Models/Loyalty.cs`: `PointsTransaction` ledger (the balance is the sum). `OrderItem` gets `PointsUsed`, `PointsDiscount`, `PointsEarned`, `PointsSettled`. `Order` gets `PointsUsed` and `PointsDiscount`. `ApplicationUser` gets `ReferralCode`, `ReferredById` and `ReferralRewarded`. `MarketplaceSetting` gets the loyalty numbers.
2. `Services/LoyaltyService.cs`: `Plan()` (how much points can take off), `Spread()` (share over the lines), the invite code, and `SweepAsync()`, run every minute by `LoyaltySweepService`, which earns, gives back, takes back and pays invite bonuses.
3. `OrderService.PlaceOrderAsync`: inside the serializable transaction, the points dollars are **added to each line's PlatformDiscount** (the marketplace pays, so the seller's earning doesn't change), and a negative `Redeemed` row is written.
4. Checkout: `UsePoints` on `CheckoutViewModel`, the box in `Views/Checkout/Index.cshtml`. Order pages show it via `Helpers/OrderMoney.cs` ("Loyalty points" row).
5. Invites: `AccountController.Register` keeps `?ref=` in a cookie for 30 days. `UseInviteAsync` links new buyers (also via Google/Facebook).
6. `Controllers/PointsController.cs` + `Views/Points/Index.cshtml`. Admin: `AdjustPoints` on `UsersController` (Finance) and `SaveLoyalty` on `SettingsController`.

Tests: `tests/e2e/round10.js` (76 checks).

## E. Round 11 in short: store games

One database migration, `Data/Migrations/*_StoreGames.cs`. Same order as before: model → DbContext → migration → service → controller → view → menu link → translations → test.

1. `Models/Giveaway.cs`: `Giveaway` (kind, dates, smallest order, status, review note), `GiveawayPrize` (type, value, product, how many, chance) and `GiveawayEntry` (one per delivered order and game; holds the prize, coupon code or prize order). `Coupon` gets `OnlyForUserId` and `CouponService.QuoteAsync` refuses a personal code for anyone else. `PointsReason` gets `GiveawayPrize`.
2. `Data/ApplicationDbContext.cs`: the three tables, enums stored as text, a unique index on (game, order) so one order can't count twice.
3. `Services/GiveawayService.cs`:
   - `SaveAsync` checks the form (dates, at most 62 days, 1–8 prizes, limits per prize type) and always sets the game back to **Pending**.
   - `ReviewAsync` / `StopAsync` are for admins; `CancelAsync` is for the seller, before the game starts.
   - `SpinAsync` runs in a serializable transaction and picks a slot at random by its chance among the slots still open.
   - `SweepAsync`, run every minute by `GiveawaySweepService`, adds entries for newly delivered orders and draws lucky draws that have ended.
   - `AwardAsync` gives the prize: personal coupon, points row, or `PrizeOrderAsync` (a $0 order).
4. `Services/Notifier.cs` (+ pass-throughs in `Hubs/LiveHub.cs`): game to approve, approved/rejected/stopped, new entry or spin, you won, winners picked.
5. Seller: `Areas/Seller/Controllers/GiveawaysController.cs` + views (list, form, details). Admin: `Areas/Admin/Controllers/GiveawaysController.cs` + views (Catalogue policy), menu link, and "Store games" in the activity log's section names.
6. Buyer: `Controllers/GamesController.cs`: "My games" (`Index`, the wheel), `Spin` (JSON) and the public `Details` page. The wheel is a CSS `conic-gradient`; the script turns it so the winning slot stops under the pointer. Shared partials: `_GameStatus`, `_GameInfo`, `_StoreGames` (store and product pages). Badge in `_LoginPartial.cshtml`. Styles at the end of `wwwroot/css/site.css`.

Tests: `tests/e2e/round11.js` (76 checks).

## F. Round 12 in short: product approval, questions, cart reminders

One database migration, `Data/Migrations/*_ApprovalQuestionsCartReminders.cs` (the default values for the new settings were set by hand to 24 hours / on / on).

1. **Product approval**
   - `Models/Enums.cs`: `ProductApproval` (Approved, Pending, Rejected). `Models/Product.cs`: `Approval`, `ApprovalNote`, `ApprovalCheckedAtUtc`. Old products get "Approved" from the column default.
   - `Services/ProductQueries.cs`: `IsVisible` also needs `Approval == Approved`, so every page that uses `.Visible()` hides waiting products. Flash sales and store games check it too.
   - `Areas/Seller/Controllers/ProductsController.cs`: a new product is **Pending** when `MarketplaceSetting.RequireProductApproval` is on; saving a rejected product sends it back to Pending.
   - `Areas/Admin/Controllers/ProductsController.cs`: `Approvals`, `Approve`, `Reject` + `Views/Products/Approvals.cshtml`. Menu link with a badge in `Views/Shared/_Layout.cshtml`.
2. **Questions and answers**
   - `Models/ProductQuestion.cs` + DbSet. `Services/QuestionService.cs`: `AskAsync` (checks length, 5 a day, not your own product, no repeat), `AnswerAsync`, `SetHiddenAsync`.
   - Buyer: `ProductsController.Ask` and the `#questions` section in `Views/Products/Details.cshtml`.
   - Seller: `Areas/Seller/Controllers/QuestionsController.cs` + view (tabs To answer / Answered). Admin: `Areas/Admin/Controllers/QuestionsController.cs` (Moderation policy) + view.
3. **Cart reminders**
   - `Cart.ReminderSentAtUtc`; `ApplicationUser.CartRemindersOff` and `CartReminderCouponPercent`; `MarketplaceSetting.CartRemindersEnabled` and `CartReminderHours`.
   - `Services/CartReminderService.cs`: `SweepAsync` finds carts not changed for the set hours (and not older than 7 days), makes the store coupons ("BACK" + 6 letters, personal, one use, 3 days) and calls `INotifier.CartReminderAsync`. `CartReminderSweepService` runs it every `CartReminders:IntervalSeconds` (default 300).
   - `CartService.UpdateAsync` now also updates the cart's `UpdatedAtUtc`, so a changed cart can be reminded again.
   - Seller page `Areas/Seller/Controllers/SettingsController.CartReminder`; buyer switch in My Profile (`ProfileViewModel.CartReminders`); admin settings in `SettingsController.SaveShopRules`.
4. `Services/Notifier.cs` (+ `Hubs/LiveHub.cs`): product approved/not approved, new question, question answered, cart reminder.

Tests: `tests/e2e/round12.js` (66 checks).

## G. Round 13 in short: Riel prices, recently viewed, store holiday

One database migration, `Data/Migrations/*_RielRecentHoliday.cs` (defaults set by hand: Riel on, 4,100).

1. **Prices in Riel**
   - `Models/Settings.cs`: `ShowRielPrices`, `RielPerDollar` (1,000–10,000). Admin form in `Areas/Admin/Views/Settings/Index.cshtml`, saved by `SettingsController.SaveRiel`.
   - `TagHelpers/RielTagHelper.cs`: write `<riel usd="@price" />` in any buyer page; it prints "≈ 41,000 ៛" (rounded to 100) or nothing when switched off. Registered with `@addTagHelper *, OnlineStore` in `Views/_ViewImports.cshtml`.
   - Used in `_ProductCard`, `Products/Details` (plus `data-usd` on options and a few lines in `wwwroot/js/site.js` part 9), `Cart/Index`, `Checkout/_CheckoutSummary`, `_OrderSummary`.
2. **Recently viewed**
   - `Helpers/RecentlyViewed.cs` reads and writes the `recently-viewed` cookie (product ids, newest first, at most 20). `ProductsController.Details` adds to it; `ClearRecent` empties it.
   - `ViewComponents/RecentlyViewedViewComponent.cs` + `Views/Shared/Components/RecentlyViewed/Default.cshtml`, shown with `@await Component.InvokeAsync("RecentlyViewed")` on the home page and (with `except`) on the product page. Only `.Visible()` products are shown.
3. **Store holiday**
   - `ApplicationUser`: `HolidayFrom`, `HolidayUntil` (dates), `HolidayMessage`, and `ClosedUntil(today)` / `ClosedUntilToday`, which give the last closed day while the store is closed. Nothing runs in the background: the dates decide.
   - Seller page `Areas/Seller/Controllers/SettingsController.Holiday` / `EndHoliday` + `Views/Settings/Holiday.cshtml`, menu link, dashboard alert.
   - Checks: `CartService.AddAsync` refuses, `CartService.GetAsync` marks cart lines, `OrderService.PlaceOrderAsync` refuses; `CartReminderService` gives no coupon for a closed store.
   - Shown to buyers in `Products/Details` (no Add to cart), `Products/Index` (store page) and `_ProductCard` (badge).

Tests: `tests/e2e/round13.js` (56 checks).

## H. Round 14 in short: follow a store, price drops, buy again

One database migration, `Data/Migrations/*_FollowPriceDrop.cs`.

1. **Follow a store**
   - `Models/StoreFollow.cs` (buyer, store, when, last news e-mail) with a unique index on (buyer, store).
   - `Controllers/FollowsController.cs`: `Toggle` (follow / stop) and `Index` ("Stores I follow"). The button is the shared partial `Views/Shared/_FollowButton.cshtml`, used on the store page and the product page. Followers on the seller dashboard.
   - `Product.SaleSetAtUtc` is set when the seller saves a new sale price (`Areas/Seller/Controllers/ProductsController.Map`) or a flash sale is applied (`FlashSaleService.Apply`), so "started a sale" can be found.
2. **Price drops**: `WishlistItem.LastAlertPrice` and `ApplicationUser.PriceAlertsOff` (switch in My Profile).
3. `Services/ShopperAlertService.cs`:
   - `SweepFollowsAsync`: for each follow not told in the last 20 hours, products that became visible or went on sale since the last e-mail.
   - `SweepPriceDropsAsync`: wishlist items now at least 5% under the last price told; one e-mail per buyer.
   - Both run in `ShopperAlertSweepService` every `ShopperAlerts:IntervalSeconds` (default 900). E-mails in `Notifier.StoreNewsAsync` / `PriceDropAsync` (+ `Hubs/LiveHub.cs`).
4. **Buy again**: `CartService.BuyAgainAsync` (uses `AddAsync`, so all cart rules apply: stock, holiday, own product) and `OrdersController.BuyAgain`. Buttons in `Views/Shared/_OrderTable.cshtml` (buyer only) and `Views/Orders/Details.cshtml`.

Tests: `tests/e2e/round14.js` (46 checks).

## Tips for doing it by hand

- **Do one feature at a time.** Build, run, and try it before starting the next.
- **Never trust the browser.** Prices, pins, areas and IDs that come from a form are checked again on the server (see the `InCambodia` check, the sale-price rules and the policies).
- **Run the existing tests after each feature** to be sure nothing old broke. Start the site on a fresh database, then:

  ```bash
  node tests/e2e/round8.js
  ```

  ```bash
  node tests/e2e/regress.js
  ```

- **If a migration goes wrong** before you've run the site, undo it:

  ```bash
  dotnet ef migrations remove
  ```

- **Windows server:** after building, publish again and copy the new files (see `deploy/DEPLOY-WINDOWS.md`). The new migration runs by itself when the site restarts.
