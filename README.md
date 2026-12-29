# OnlineStore – Multi-vendor Marketplace

ASP.NET Core 10 MVC · C# · Entity Framework Core 10 · SQL Server · ASP.NET Core Identity · Bootstrap 5 · JavaScript

## Features by role

| Role | What they can do | Where |
|---|---|---|
| **Buyer** | Register / log in (or **Google / Facebook**; e-mail confirmed by a link; optional **two-step login**), browse and search products (by name, description or store), filter by category, price range, stock and rating, sort (incl. top rated), browse a single store, photo gallery, add to cart (no page reload), coupon codes, checkout with **KHQR, card**, cash on delivery or bank transfer, order history, track items, cancel before shipping, **rate and review delivered products**, **live chat with sellers**, e-mail notifications, order pages that update live, **wishlist (heart on every product, price-drop notice)**, **return an item or report a problem after delivery (with photos)**, **printable invoice / receipt (Save as PDF)**, **guide video** (required before the first checkout only if the admin turns it on), **"tell me when it's back in stock" on sold-out products**, **rate the driver (1–5 stars) after delivery**, **saved addresses (Home, Work …) picked at checkout**, **choose a delivery time (morning, afternoon, evening)**, **report a fake or wrong product**, **sale prices and a Deals row**, **pin the delivery spot on a map** | `/Products`, `/Cart`, `/Checkout`, `/Pay`, `/Orders`, `/Wishlist`, `/Returns`, `/Addresses` |
| **Seller** | Register as a seller (store needs admin approval; **two-step login required**), dashboard (earnings, items to ship, low stock), **must watch the seller guide video before using the Seller Center**, add / edit / hide / delete products with **up to 8 photos (the admin sets the limit)**, **switch off payment methods for their store**, **chat with the marketplace**, stock and **options (size / colour, each with its own stock and price)**, **see how many buyers wait for a sold-out product**, **sale price with an end date**, **store location pin**, see orders containing their products, mark items shipped (with tracking number) and delivered, cancel an item they can't fulfil, **own coupons**, **reply to reviews**, **earnings after commission and payout requests**, **live chat with customers (text and voice)**, **live sales charts**, **answer return requests (send back / refund and keep / refuse)**, **packing slip / invoice**, **export sales and payouts to Excel or CSV** | `/Seller` |
| **Driver** | Register as a driver (motorcycle, tuk-tuk or car, plate, provinces, ID photo; needs admin approval), go online / offline, see delivery jobs in their provinces live, accept, pick up, deliver with the buyer's 4-digit code, delivery history, **earn the delivery fee and request payouts**, **must watch the driver guide video before taking jobs**, **chat with the marketplace**, **see their star rating from buyers**, **Directions buttons to the store and the buyer** | `/Driver` |
| **Admin** | **Two-step login required**, **Live dashboard with charts** (products, customers, sellers, pending orders, transfers to verify, commission, payouts to send, refunds due, reviews, best sellers), approve / suspend sellers, **approve / suspend drivers, view driver ID photos, record cash handed in by drivers**, **commission per seller**, manage categories, unlist any product, view customers and sellers, lock / unlock accounts, **mark an e-mail as confirmed, turn off two-step login for someone who lost their phone**, view and filter all orders, mark bank transfers received, cancel orders, **marketplace coupons, seller payouts, refunds, review moderation, read-only chat view**, **decide disputed returns**, **invoices**, **export orders, order lines, sales by store, payouts and returns to Excel or CSV**, **Settings: photo limit, guide videos (required or not, replace, ask everyone to watch again, who has watched)**, **store rules: photo limit and payment methods per store**, **support chat with sellers and drivers**, **driver ratings (average and comments)**, **reported products (hide or dismiss)**, **Team & access: staff with only Support, Finance or Catalogue** | `/Admin` |

## Business rules

* **Visibility:** a product appears in the shop only if it is listed **and** its seller is **Approved**. Suspending a seller hides all their products at once.
* **Prices are checked on the server:** checkout always charges the current database price, never a price sent by the browser. The cart flags items whose price changed since they were added.
* **No overselling:** checkout runs in a serializable transaction and `Product.RowVersion` detects parallel stock changes. Stock is reduced when the order is placed and restored when an order or item is cancelled.
* **Cart checks:** quantity is limited to stock and to `MaxQuantityPerItem` (20). Sellers cannot buy their own products. Items that became unavailable or out of stock block checkout until they are fixed.
* **Delivery fee:** by the buyer's **province**, set by **each seller**, who ships and receives the fee (see **Delivery fees by province**). In a multi-store order, each store charges its own fee.
* **Multi-seller orders:** each order line belongs to one seller, who only ever sees and updates their own lines. The order status follows its lines:
  * all lines Pending → **Pending**
  * some shipped or delivered → **Processing**
  * all shipped or delivered → **Shipped**
  * all delivered → **Delivered**
  * all cancelled → **Cancelled**
* **Payments:**
  * *Cash on Delivery* is marked **Paid** automatically when the whole order is delivered.
  * *Bank Transfer* requires a reference at checkout; an admin verifies it and marks it **Paid**.
  * *KHQR* and *Card* are paid online right after checkout (see **Online payments** below). Sellers can't ship such an order until it is paid.
  * Cancelling a paid order sets the payment to **Refunded** and records the amount as **Refund due**. Cancelling one item of a paid order adds that item's amount to Refund due. An admin sends the money back and clicks **Mark refund sent**.
* **Cancellation:** a buyer can cancel while the order is Pending. An admin can cancel until any item is delivered. A seller can cancel a pending line they can't fulfil; the order total is recalculated.
* **History is kept:** products with orders can't be deleted (they are hidden instead), and categories with products can't be deleted.

## Languages (English · ខ្មែរ · 中文)

The whole site is available in **English**, **Khmer** and **Simplified Chinese**. Visitors choose a language from the **🌐 menu** in the top bar; the choice is saved in a cookie for one year. A first-time visitor gets their browser's language if it is one of the three, otherwise English.

What is translated: every page, button, menu, form label, placeholder, validation and password error, success/error message, order/payment/seller status, and the seeded category names. Dates follow the language (`10 Nov 2026`, `10 វិច្ឆិកា 2026`, `2026年11月10日`). Prices stay in US dollars. Product names and descriptions are shown exactly as the seller typed them.

How it works:
* `Resources/km.json` and `Resources/zh-Hans.json` hold `"English text": "translation"` pairs. English is the key, so a missing translation falls back to readable English.
* Views use `@L["Text"]`, or `@L["Only {0} left", stock]` for text with values. Controllers and services get `IStringLocalizer<SharedResource> L` injected.
* `Localization/JsonStringLocalizer.cs` loads the files; `Localization/Languages.cs` lists the languages.
* In Development, any text without a translation is logged as `Missing translation [km]: ...`, so new strings are easy to find.
* Fonts: Noto Sans Khmer and Noto Sans SC are loaded from Google Fonts, with system fonts as fallback.

**To add or change a translation**, edit the JSON files (keep `{0}`, `{1}` placeholders) and restart the app. **To add a language**, add it to `Languages.All` and create `Resources/<culture>.json`.

## Getting started

### Prerequisites
* [.NET 10 SDK](https://dotnet.microsoft.com/download)
* SQL Server 2019+ or SQL Server LocalDB

### 1. Connection string
`appsettings.json` → `ConnectionStrings:DefaultConnection`. The default uses LocalDB:

```text
Server=(localdb)\MSSQLLocalDB;Database=OnlineStoreDB;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True
```

For SQL Server with a login (or Docker):

```text
Server=localhost,1433;Database=OnlineStoreDB;User Id=sa;Password=<password>;TrustServerCertificate=True;MultipleActiveResultSets=true
```

### 2. Store settings
In the `Store` section, set the **bank account buyers transfer to** (`BankName`, `BankAccountName`, `BankAccountNumber`). The account number is a placeholder until you change it.

### 3. Run
```bash
dotnet run --launch-profile OnlineStore
```
(The profile in `Properties/launchSettings.json` starts it in **Development** mode on http://localhost:5080 with the demo accounts. In Visual Studio just press F5; step by step: `deploy/BUILD-IN-VISUAL-STUDIO.md`.)
On startup the app **applies the EF Core migrations automatically** and seeds roles, demo accounts, 6 categories, 12 products from 2 sellers, 2 sample orders, one review and two coupons: `WELCOME10` (marketplace, 10% over $20) and `GREEN2` (Green Market, $2 off over $10). In Development, card and KHQR use the **payment simulator**, and e-mails are saved as `.eml` files in `App_Data/mail`.

To manage the database by hand instead:
```bash
dotnet tool install --global dotnet-ef
dotnet ef database update
dotnet ef migrations add <Name> -o Data/Migrations
```

### Demo accounts
| Role | Email | Password |
|---|---|---|
| Admin | admin@onlinestore.local | Admin@12345 |
| Seller (TechHub Phnom Penh) | seller@onlinestore.local | Seller@12345 |
| Seller (Green Market) | greenmarket@onlinestore.local | Seller@12345 |
| Seller awaiting approval | newseller@onlinestore.local | Seller@12345 |
| Buyer | buyer@onlinestore.local | Buyer@12345 |
| Driver (Rith Sok, Phnom Penh and Kandal) | driver@onlinestore.local | Driver@12345 |
| Staff, Support only (Sreyneang) | support@onlinestore.local | Staff@12345 |

In **Development**, the demo accounts log in without two-step login (`Account:RequireTwoFactorFor` is `""` in `appsettings.Development.json`). On a real server, admins and sellers set it up at their first log-in. To try that locally, set `Account__RequireTwoFactorFor=Admin,Seller` before `dotnet run`. "Continue with Google / Facebook" open a test page in Development (see *Logging in* below). New accounts get their confirmation e-mail as a file in `App_Data/mail`. The demo seller and driver are asked to watch their guide video at first use, like real accounts.

**Change these passwords (the `Seed` section) before deploying.** Store the connection string and passwords in environment variables or user secrets in production.

## Automated tests

```bash
dotnet test tests/OnlineStore.Tests
```

About 100 tests of the money rules (checkout totals, delivery, coupons, points, commission, cancellations and refunds), the request limits, the captcha and phone log-in by SMS. They need no SQL Server and take a few seconds. GitHub runs them on every push (`.github/workflows/tests.yml`). See [tests/OnlineStore.Tests/README.md](tests/OnlineStore.Tests/README.md). The browser tests are in `tests/e2e`.

## Deploying to Windows Server (IIS)

See **[deploy/DEPLOY-WINDOWS.md](deploy/DEPLOY-WINDOWS.md)**. In short: install the .NET 10 Hosting Bundle, run `deploy/create-database.sql` in SSMS, then run `deploy/Install-OnlineStore.ps1` as Administrator. On a live server set `"Seed": { "SampleData": false }` (the installer does this), so no demo shops, products or orders are created.

## Project structure

```
Areas/
  Admin/    Dashboard (+ charts), Orders (refunds, invoice, export, sales by store), Returns (decide, export), Products, Categories, Users (buyers + sellers, commission), Coupons, Payouts, Reviews, Conversations (read-only chats), Delivery (default fees), Couriers, Drivers (approval, ID photo, cash, ratings), Reports (reported products), Team (staff and their areas), Settings (photo limit, guide videos), Support (chat with sellers and drivers)
  Driver/   Jobs (available, mine, pick up, deliver with code, history), Earnings (payouts), Profile (vehicle, provinces)
  Seller/   Dashboard, Products (CRUD + up to 8 photos), Orders (ship with courier, deliver, cancel item, discount, packing slip, export), Returns, Earnings (payouts, export), Delivery (fees per province, couriers), Coupons, Reviews, Settings (payment methods, store location)
Controllers/  Home, Products (catalogue, share previews), StockAlerts (back-in-stock), Addresses (saved addresses), Reports (report a product), Cart, Checkout, Pay (+ webhook, simulator), Orders (buyer, invoice, rate driver), Wishlist, Returns (buyer), Reviews, Messages (chat + voice), Account (+ forgot password, e-mail confirmation, Google/Facebook), TwoFactor (set-up, codes, log-in step), DevOAuth (test sign-in page), Telegram (webhook, connect), Guide (guide videos, watch to the end)
Data/         ApplicationDbContext, DbSeeder, Migrations
Helpers/      Geo (map pins, Google Maps links), PaginatedList, badges and money formatting, MustBeTrue validation
Models/       ApplicationUser, Category, Product, Cart, CartItem, Order, OrderItem, Payment, enums, ViewModels
Services/     CartService, OrderService (checkout + order workflow), CouponService, ReviewService, PayoutService,
              Notifier + Email (queued e-mails), ProductQueries, LocalImageStorage, StoreSettings
Services/Payments/  PaymentService, gateways (Simulator, ABA PayWay, Bakong KHQR), KhqrGenerator, PaymentSweepService
Services/     ChatService (conversations, messages, unread), DeliveryService (fees per province and store),
              JobService (marketplace driver jobs, driver ratings), DriverDocuments (ID photos in App_Data),
              VoiceStorage (chat voice messages in App_Data), Telegram (bot: queue, sender, polling/webhook, account link),
              AccountSecurity (account settings, two-step filter, claims, confirm-link tokens, Google/Facebook simulator),
              WishlistService, ReturnService (+ ReturnPhotos in App_Data/returns), ExportService (Excel via ClosedXML, CSV),
              MarketplaceSettings (admin settings, StorePayments), GuideService (+ GuideGateFilter),
              StockAlertService (+ StockAlertSweepService, back-in-stock notices), AddressService (saved addresses),
              ProductReportService (reports, hide / dismiss), TeamService + StaffAccess (staff areas, policies)
Hubs/         LiveHub (SignalR), LiveEvents, LiveNotifier (e-mail + live updates)
wwwroot/      lib/chart.js (Chart.js 4.4.7, MIT), lib/signalr (@microsoft/signalr 8.0.7, MIT), js/live.js (real-time), js/charts.js, js/chat.js, js/guide.js, guides/ (guide videos), img/share.png (default share picture), lib/leaflet (Leaflet 1.9.4, BSD-2, maps), js/map-pin.js, site.css, site.js (AJAX add-to-cart, quantity auto-update, form toggles, confirmations, photo preview)
```

## Security
* ASP.NET Core Identity with hashed passwords, unique e-mail and log-in phone number, lockout after 5 failed logins.
* **New accounts confirm their e-mail**; **two-step login** (authenticator app) is required for admins and sellers; optional **Google / Facebook** login (see *Logging in*).
* Role-based `[Authorize]` on every Buyer, Seller and Admin controller.
* **Ownership checks:** sellers' queries are always filtered by their own user id (editing another seller's product returns 404); buyers only see their own cart and orders.
* Global anti-forgery validation on every POST; local-only return URLs.
* Image uploads: JPG/PNG/WEBP only, 5 MB max, random file names, stored in `wwwroot/uploads/products`.
* **Request limits** (`RateLimits` section): per IP address, 20 log-in or two-step code tries in 5 minutes, 10 new accounts an hour and 10 password e-mails in 15 minutes; per user, 20 coupon codes in 10 minutes and 30 questions, reports, reviews or chat messages a minute. Above that, the visitor sees "Too many tries. Please wait … minute(s)". Off in Development, so the browser tests can run.
* **Captcha** (`Captcha` section, Cloudflare Turnstile, off until the keys are set): on sign-up and "Forgot password", and on the log-in form after 3 wrong passwords from one address. Most people never see a puzzle.
* **SMS codes** (see *Phone log-in by SMS*): 6 digits, one use, 10 minutes, thrown away after 5 wrong tries; one code a minute and 5 a day per number, 5 code requests per 15 minutes per IP address, and the captcha on the "Send me a code" forms. Only a hash of each code is kept.
* **Browser security headers** on every response (`Security` section): `X-Content-Type-Options: nosniff`, `X-Frame-Options: SAMEORIGIN`, `Referrer-Policy`, `Permissions-Policy` (location, microphone, camera only for the site itself) and a Content-Security-Policy. The always-on part stops other sites from framing the shop (clickjacking) and blocks plug-ins. The **full policy** (scripts, styles, images and frames only from the site, Google Fonts, Cloudflare Turnstile and the payment gateway's form) starts in **`ReportOnly`**: nothing is blocked, and browsers send what *would* be blocked to `/csp-report`, which is written to the log as `CSP report: …`. After a week with no unexpected reports from real pages (try sign-up, checkout, payment, chat, the map pin and the guide videos), set `Security:ContentSecurityPolicy` to `Enforce`. `Off` keeps only the always-on part. `Security:HstsDays` (365) is how long browsers insist on HTTPS in Production. The pages still use inline scripts and styles, so the policy allows them; removing them is the next step to make it stricter.
* No card data is collected or stored. Payment status is only changed on the server: by delivery, by an admin, or after the gateway's own API confirms an online payment. Webhooks are never trusted on their own, and the simulator's are HMAC-signed.

* **Security check** (Admin → Security check, full admins only): a green / yellow / red page that reads the running site and says what is safe, what to improve and what to fix before going live: HTTPS, HSTS, Content Security Policy mode, allowed hosts, public web address, rate limits, Development vs Production mode, demo data, **administrator and demo accounts still using the well-known setup passwords**, two-step login, captcha, payment gateway (simulator or sandbox on a live site, missing keys), e-mail, database login (`sa`, LocalDB), and backup status. It changes nothing and never shows a secret, only "set" or "not set". It also lists the things only you can check by hand (firewall, updates, certificate renewal, off-site backups).

## Online payments (KHQR and card)

`Payments:Card` and `Payments:Khqr` choose a gateway for each method:

| Gateway | Methods | Settings |
|---|---|---|
| `PayWay` (ABA PayWay) | Visa / Mastercard / UnionPay / JCB and ABA KHQR, on PayWay's hosted page | `Payments:PayWay` → `MerchantId`, `ApiKey`, `BaseUrl` (sandbox or live) |
| `Bakong` (NBC Bakong KHQR) | KHQR for any Bakong-member bank app | `Payments:Bakong` → `AccountId`, `Token`, merchant name and city |
| `Simulator` | Both, without money: a test page approves or declines | On in Development (`appsettings.Development.json`), refused on a live server |
| `""` | Method switched off | |

Flow:

1. **Checkout.** The order is created with payment *Pending* and the stock is reserved. The buyer goes to `/Pay/{orderId}`.
2. **Pay.**
   * **KHQR:** the site builds a dynamic KHQR (EMVCo/KHQR format with CRC16, `Services/Payments/KhqrGenerator.cs`) and shows it as a QR code.
   * **Card:** the browser posts a signed form (HMAC-SHA512) to PayWay's checkout.
3. **Confirmation.** The site *never* trusts the browser or a webhook body:
   * PayWay calls `POST /payments/webhook/payway`, and the site then asks PayWay's Check Transaction API for the real status and amount.
   * For Bakong, the pay page and a background job ask `check_transaction_by_md5`.
   * The simulator sends an HMAC-signed webhook through the same code path.
   * The amount and currency must match before the order becomes **Paid**. A serializable transaction makes sure a webhook and a poll arriving together are applied only once.
4. **Time limit.** An order not paid within `PaymentTimeoutMinutes` (30) is cancelled by the background job (`PaymentSweepService`), and the stock is released. A payment that still arrives later is recorded as *Refund due*.
5. **Records.** Every attempt is stored in `PaymentTransactions` (shown to admins on the order).
6. **Refunds.** Money owed back on a card or KHQR payment (*Refund due*) is sent back through the same gateway by the background job, within a minute. See *Automatic refunds* below.

No card data ever reaches this site.

### Automatic refunds

When a paid card or KHQR order (or one of its items) is cancelled, a return is refunded, or a seller gives a discount after payment, the amount goes to **Refund due**. If the gateway that took the payment can refund, the site sends it back by itself (`Services/Payments/RefundService.cs`), and the buyer gets a "Refund sent" e-mail.

| Gateway | Refunds |
|---|---|
| `Simulator` | Yes. Set `Payments:SimulatorRefunds` to `Refuse` to see what a failed refund looks like. |
| `PayWay` | Yes, once `Payments:PayWay:RefundsEnabled` is `true` and `RsaPublicKey` holds the RSA public key PayWay gives for its Refund API. **Off by default:** ask PayWay to confirm the request format for your merchant account and try one refund in the sandbox first. |
| `Bakong` | No: Bakong KHQR has no refund API. Send the money from your bank app and click **Mark refund sent**. |
| Cash on delivery, bank transfer | No. Send the money and click **Mark refund sent**. |

Safety rules:
* A refund is saved as **Sending** before the gateway is called, so the same money is never sent twice, also when two admins click at the same time.
* A refund is never more than the payment brought in. Anything above that stays as *Refund due* for the admin.
* If the gateway says no, or gives no clear answer (for example a time-out), the refund is marked **Failed** and **is not tried again by itself**, because the money may already be on its way. The admin checks the gateway's portal, then clicks **Send refund of … through …** again, or sends the money by hand and clicks **Mark refund sent**.
* A refund still *Sending* after 10 minutes (the site stopped while waiting) is marked *Failed* in the same way.
* Every refund is listed on the admin order page under **Refunds through the gateway**. Switch the background job off with `Payments:AutoRefunds` = `false`; the button still works.

## Delivery fees by province

Buyers choose their **province or city**: one of Cambodia's 24 provinces plus Phnom Penh (`Models/Delivery.cs`). They pick it at registration, in their profile or at checkout, and checkout remembers the last one.

**Who sets the prices**
* **Each seller**, under **Seller Center → Delivery fees**:
  * a default fee;
  * an optional *free delivery over $X* (for that store's items in one order);
  * per province, its own price or **No delivery**.
* **The admin**, under **Admin → Delivery fees**: the marketplace defaults, used by every seller who hasn't saved their own prices.
* A seller can return to the marketplace prices at any time.

**Marketplace defaults on first start:** other provinces $3.00, Phnom Penh `Store:DeliveryFee` ($1.50), free over `Store:FreeDeliveryThreshold` ($30). After that, these two settings are no longer used; prices are edited in the forms.

**How the fee is worked out** (`Services/DeliveryService.cs`, always on the server):
1. Each store in the cart is priced separately: the province's own price, or the store's default.
2. Delivery is free when that store's subtotal reaches its free-delivery amount.
3. If a store doesn't deliver to the province, its items are flagged and the order is refused.

**What the buyer sees:** one delivery line per store in the cart, at checkout (updated without reloading when the province changes), on the order page and in e-mails. The product page shows "Delivery to {province}: $x".

**Money:** the seller ships, so their delivery fee is added to their earnings (`OrderItem.DeliveryShare`, spread over that seller's lines) and paid out with them. No commission is taken on delivery.

**Cancellations:**
* When a seller cancels an item, their fee is re-priced for what is left; a paid order is never charged more.
* Orders from before this feature keep their single marketplace fee.

**Admin:** orders can be filtered by province, and the dashboard has an **Orders by province** chart.

## Live dashboards (charts)

The **admin** and **seller** dashboards have Chart.js charts. You can switch between 7, 30 and 90 days.

| Dashboard | Charts |
|---|---|
| Admin | payments received per day (KHQR/card shown separately) with orders per day, orders by status, commission per month (6 months), best-selling products by revenue |
| Seller | sales and earnings per day, items by status (to ship, shipped, delivered), best sellers by units. Unpaid card/KHQR orders are left out. |

The data comes from `Admin/Dashboard/ChartData` and `Seller/Dashboard/ChartData` (JSON, role-protected).

**Live updates:** one SignalR connection per open page (`/hubs/live`, `Hubs/LiveHub.cs`).
- When an order is placed, paid, shipped, delivered or cancelled, the server pushes an event to the admins, the sellers in that order, and the buyer.
- Open pages then reload their charts, and refresh the parts marked `data-live-region`: dashboard tiles, latest orders, order lists, and the buyer's order page. A small pop-up names the order.
- The **● Live** pill shows the connection state; it reconnects by itself.
- This happens in `LiveNotifier`, which wraps the e-mail notifier, so every event that sends an e-mail also updates the screens.

## Live chat

Buyers and sellers chat in real time:
- **Chat with seller** on any product page;
- **Message {store}** on the buyer's order page;
- **Message buyer** on the seller's order page.

How it works:
- **One conversation per buyer and store.** A message can carry a link to a product or an order.
- **Messages** page (icon in the top bar, with an unread badge): conversations on the left, the open chat on the right (one panel at a time on phones). Enter sends; Shift+Enter starts a new line.
- **Delivery:** messages are sent with a normal anti-forgery-protected POST and delivered to both sides through SignalR. Pop-ups, the unread badge and the list update live.
- **Rules:**
  * Only a **buyer** can start a chat with a store.
  * A **seller** can only start one with a customer who ordered from them.
  * Only the two participants can read it (others get 404).
  * Messages are up to 2000 characters, at most 20 per minute.
  * Text is always shown as text, never as HTML.
- **Admin → Chats** gives a read-only view for disputes.

## E-mail notifications

`Email` section: SMTP host, port, SSL, user name, password and sender. `PickupDirectory` writes `.eml` files instead of sending them; Development uses `App_Data/mail`. With no host and no pickup folder, e-mails are only logged.

E-mails are queued and sent in the background (`EmailSenderService`, three attempts), so a slow mail server never slows a page. Each e-mail is written in the recipient's language (`ApplicationUser.PreferredLanguage`, saved when they pick a language).

| Who | When |
|---|---|
| Buyer | order received, payment received, item shipped (with tracking), order delivered (asks for a review), order or item cancelled (with any refund) |
| Seller | new order (card/KHQR orders only after payment), order cancelled, new review, store approved or suspended, payout sent or rejected, return requested / decided / refunded |
| Buyer (returns) | return accepted (with the store's instructions), refused, refunded, closed by the marketplace |
| Admins | a buyer asked the marketplace to decide a return |

## Reviews

Only a buyer who **received** the product (a delivered order line) can review it: 1–5 stars and a comment, one review per product, editable and deletable. Reviews show "Verified purchase" and a shortened name ("Demo B.").

Sellers reply publicly under **Seller Center → Product reviews**. Admins hide abusive reviews under **Admin → Reviews**; hidden reviews don't count.

`Product.RatingAverage` and `RatingCount` are kept up to date, for star ratings on cards, sorting by "Top rated" and the rating filter.

## Product photos

Each product has up to **8 photos** (`ProductImages`). The admin sets how many under **Admin → Settings → Photos per product** (1–8, for all stores), and can give a store its own limit under **Sellers → open the store → Store rules**. Photos saved before a limit was lowered stay; only new uploads are blocked (checked in the browser and on the server). Sellers upload several at once, remove photos and choose the cover. The cover is copied to `Product.ImageUrl`, so lists need no join. The product page shows a gallery with thumbnails. Existing single photos were moved over by the migration.

## Coupons (one per store + one marketplace coupon)

**Two kinds of coupon**
* **Store coupons** (**Seller Center → My coupons**): only for that store's products, paid by the seller (they reduce the seller's earning).
* **Marketplace coupons** (**Admin → Coupons**): for the whole order, paid by the marketplace (sellers still earn their full price).

**Coupon settings:** percentage (with an optional maximum) or fixed amount, minimum spend, start and end dates, total uses, uses per buyer, and on/off. Codes are unique and stored upper-case.

**Stacking.** A buyer who orders from several stores can use **one coupon per store plus one marketplace coupon**. They type every code into the same box: a store coupon is applied to that store's items, a marketplace coupon to the whole order. A second code for the same store replaces the first. The applied coupons are listed per store and can be removed one by one.

**How the amounts are worked out**
1. Each store coupon is calculated on that store's items.
2. The marketplace coupon is calculated on what is left after the store coupons (minimum spend included).
3. All coupons are checked again inside the checkout transaction.
4. Usage counts orders that are not cancelled.

**Where each discount is stored:** per order line, `PlatformDiscount`, `StoreDiscount` and `ManualDiscount`, with `DiscountAmount` as their sum. Coupons used on the order are in `OrderCoupons`, and codes in the cart are in `CartCoupons`. The migration moved the old single-coupon data into these.

**Order pages and e-mails** list each coupon with its store.

## Seller discount before delivery

On their part of an order, a seller can give a discount: an amount or a percentage, with a reason the buyer sees (**Discount for the buyer** card on the seller's order page).

**Who pays and how much**
* **Paid by the seller:** it reduces their earning. Commission is taken on the lower price.
* **Maximum:** the value of the seller's items after coupons, and at most `Store:MaxSellerDiscountPercent` (100%) of it.

**When**
* Allowed until the seller's items are delivered.
* One discount per store per order: changing it replaces it.

**Effect on the payment**
* Cash on delivery: the buyer pays the courier less.
* Already paid: the difference is added to **Refund due**, and on a paid order the discount can only go up.

**Afterwards**
* **Cancelled items:** if the seller later cancels an item, the discount moves to their remaining items (never more than those are worth).
* **Buyer is told:** by e-mail, and their order page updates live.

## Delivery companies

**Admin → Delivery companies** lists the couriers: name, phone, tracking page, "seller's own driver", active.
* **Seeded:** J&T Express, Vireak Buntham Express, CE Express, Grab Express, Nham24, and *Own delivery (our driver)*.
* **Tracking page:** an `https://` address with `{0}` where the tracking number goes. Add the real ones. None are seeded, so no wrong link is shown.
* **Old orders:** a company already used on orders can only be switched off, so old orders keep its name.

**Sellers** tick the companies they work with and a default (**Seller Center → Delivery fees**, bottom of the page).

**When shipping** the seller picks the company (the default is preselected), with an optional tracking number and driver name and phone. The driver phone is required for "own delivery".

**The buyer** sees "Shipped with J&T Express · Tracking: … · **Track parcel**" with the driver's or courier's phone as a call link, on the order page and in the "shipped" e-mail.

**Admins** can filter orders by delivery company and see how many parcels each company carried.

## Forgot password

**Log in → Forgot your password?** sends a link by e-mail to choose a new password.
* The link works for **2 hours**, only once, and only until the password is changed.
* The page gives the same answer whether or not the address has an account, so nobody can use it to find out who is registered. One e-mail per address every 2 minutes.
* Wrong-password lockouts (15 minutes) are cleared after a reset; an account an admin locked stays locked.
* Needs SMTP in the `Email` section (see DEPLOY-WINDOWS.md). Reset links are never sent to Telegram.

## Phone log-in by SMS

Many buyers in Cambodia have a phone number but rarely use e-mail. They can sign up and log in with only their number.

* **Sign up:** *Register → No e-mail? Sign up with your phone number*. They type a name, number and password, get a 6-digit code by SMS and type it in. The account has no e-mail. Numbers are saved as `+85512345678`; `012 345 678`, `+855 12 345 678` and `00855…` all work, and other countries need their `+` code.
* **Log in:** *Log in → Log in with a code by SMS* (no password needed), or type the phone number in the e-mail box with the password.
* **Existing accounts:** *My Profile → Log in with my phone* adds (or changes, or removes) a number after checking it with a code. An account without e-mail can't remove its number.
* **Order updates:** accounts without e-mail get the important ones by SMS (order placed, paid, shipped, delivered, cancelled, refund sent, returns, security notices …) with a link to the order. Turn this off with `Sms:OrderUpdates` = `false` (each SMS costs money). Telegram still works too.
* **Not for sellers and admins** (or anyone with two-step login on): they keep the e-mail, password and app code. Drivers and sellers sign up with e-mail.
* Settings, in the `Sms` section: `Provider` (`Twilio`, `Simulator` or empty = off), `CodeMinutes` (10), `CodesPerNumberPerDay` (5), `SecondsBetweenCodes` (60), and `Twilio:AccountSid / AuthToken / From` (or `MessagingServiceSid`). Request limit: `RateLimits:Sms`.
* **Development:** `"Provider": "Simulator"` saves each message as a text file in `App_Data/sms` instead of sending it. It is ignored on a server.
* Codes are kept in the web server's memory: fine for one server; after a restart people just ask for a new code.
* Admins see the log-in phone on each user's page, and user search finds it.

## Logging in: e-mail confirmation, two-step login, Google and Facebook

All in the `Account` section of the settings.

**E-mail confirmation** (`RequireConfirmedEmail`, default on)
* After registering, people see "Check your e-mail" and get a **Confirm my e-mail** link (it works for 3 days). Until they click it they cannot log in.
* The log-in page offers **Send me the confirmation link again** (at most one per address every 2 minutes). It only says so to someone who typed the right password, so the page doesn't reveal who has an account.
* Only applies when e-mail sending is set up (SMTP host or pickup folder). Without it, accounts are accepted immediately.
* Accounts from before this version, the demo accounts and Google/Facebook accounts count as confirmed (migration `ConfirmExistingEmails`).
* Admins see *Confirmed / Not confirmed* on each user's page and can **Mark as confirmed**.

**Two-step login** (`RequireTwoFactorFor`, default `"Admin,Seller"`)
* Set-up (**My Profile → Two-step login**, or forced for those roles): scan a QR code with Google Authenticator, Microsoft Authenticator, Authy …, type the 6-digit code, and save **10 recovery codes** (shown once; copy / download / print).
* At log-in, after the password (or Google/Facebook), the site asks for the code. "Don't ask again on this device" remembers that browser. **Use a recovery code** works when the phone is lost; each code works once, and the site warns when 3 or fewer are left.
* Admin and Seller pages (and the admins' live dashboard data) stay closed until it is on; those users are sent to the set-up page and come back afterwards. They cannot turn it off, only move it to a new phone.
* Buyers and drivers can turn it on and off themselves. List more roles (`"Admin,Seller,Driver"`) or none (`""`).
* Turning it on or off, and adding or removing a Google/Facebook login, sends a **security e-mail**. An admin can turn it off for someone who lost their phone (*Admin → user → Two-step login → Turn off*).

**Google / Facebook** (`Google:ClientId/ClientSecret`, `Facebook:ClientId/ClientSecret`; set-up steps in DEPLOY-WINDOWS.md, and a step-by-step guide in [docs/GOOGLE-FACEBOOK-LOGIN.md](docs/GOOGLE-FACEBOOK-LOGIN.md))
* "Continue with Google / Facebook" on the log-in and register pages. The first time, people confirm their name, phone, province and whether they buy or sell; the e-mail always comes from Google/Facebook.
* An e-mail that already has an account is never joined automatically: the owner logs in with the password and clicks **Connect** in **My Profile** (where logins can also be removed, except the last way to log in).
* Cancelling on Google/Facebook brings people back to the log-in page with a message.
* **Development:** `"ClientId": "Simulator"` replaces Google/Facebook with a local test page where you type any e-mail. It works only when `ASPNETCORE_ENVIRONMENT=Development`; on a server it is ignored and a warning is logged.

## Product options (size, colour …)

Sellers can add **options** to a product (Seller Center → Products → Edit → *Options*):
* Type the sizes (e.g. `S, M, L, XL`) and colours (e.g. `Black, White`) and click **Make options**. That creates every combination ("M / Black", …). Rows can also be added by hand.
* Each option has its **own stock** and, if filled in, its **own price** (empty = the product price). With options, the product's stock is their total.
* Buyers must choose an option on the product page. The page then shows that option's price and stock; sold-out options are crossed out. If the prices differ, lists show "From $x".
* The cart and orders keep the option ("Cotton T-shirt (M / Black)"), so sellers see exactly what to send. Cancelling puts the units back in that option's stock.
* Removing an option takes it out of carts; old orders keep its name.
* The sample data has a **Cotton T-shirt** (Green Market) with 8 options.

## Voice messages in chat

In the chat, the **microphone** button records a voice message (up to **2 minutes**). Tap it, talk, then **Send voice message** or **Cancel**.
* It arrives live like text, with a player and its length. The conversation list shows "🎤 Voice message".
* Clips are stored in `App_Data\voice` (not under `wwwroot`). Only the two people in the chat can play them, through `/Messages/Voice/{id}`; admins can also listen in *Admin → Chats*.
* Works in Chrome, Edge, Firefox and Safari (iPhone too). Browsers allow the microphone only on **HTTPS** pages (and `localhost`).

## Telegram notifications

Every notification that is e-mailed (order received, paid, shipped, delivered, cancelled, driver on the way, payouts, reviews, store or driver approval …) can also go to **Telegram**.
* **Connect:** My Profile → **Connect Telegram** → **Open Telegram** → press **Start**. The page updates by itself. The link holds a one-time code that works for 30 minutes.
* **Stop:** *Turn off* on the profile, or send `/stop` to the bot. If someone blocks the bot, the site disconnects them.
* Messages are in the user's language, with the items and total; the button opens the order (it needs a public `https://` address, otherwise the link is written out).
* **Set-up:** create a bot with @BotFather and put its token and username in the `Telegram` section (see DEPLOY-WINDOWS.md). With no token, Telegram is off.
* **Development:** `"BotToken": "Simulator"` (in `appsettings.Development.json`) writes the messages to `App_Data/telegram-outbox` instead of sending them, and the profile shows a **Simulate pressing Start** button.

## Delivery drivers (motorcycle, tuk-tuk, car)

People can register to **deliver** (Register → *Deliver*), next to *Buy* and *Sell*.

* **Sign-up:** phone number, vehicle (motorcycle, tuk-tuk / remorque, car / van), plate number, the provinces they deliver in, and a photo of their ID card or driving licence (JPG, PNG, WEBP or PDF, up to 5 MB).
  * The photo is stored in `App_Data\driver-documents`, outside `wwwroot`. Only admins can open it.
* **Approval:** an admin approves or suspends drivers in **Admin → Drivers**, and the driver is e-mailed either way.
* **Requesting a driver:** on an order (Seller Center → Orders) the seller clicks **Request a driver** instead of shipping with a delivery company.
  * The seller can choose *any available driver in the province*, or a **favourite driver**. A favourite gets the job alone for `Store:DriverOfferMinutes` (10); after that every driver in the province sees it.
  * The seller needs a pickup address in My Profile.
  * The seller can cancel the request until the driver has picked the parcel up.
* **Driver's phone (`/Driver`):** go online to see jobs in their provinces. The list updates live.
  * Before accepting, a job shows only the store, the province, the fee and the cash to collect. The buyer's address and phone appear after accepting.
  * Two drivers can't take the same job; the second is told it is gone.
  * A driver can give an accepted job back.
* **Pick up and deliver:** *I picked it up* marks the items shipped ("Marketplace driver", with the driver's name and phone), and the buyer is e-mailed.
  * The buyer's order page shows the driver (name, vehicle, plate, phone) and a **4-digit delivery code**.
  * The driver enters the code to finish. After 5 wrong codes the job is locked; call the buyer or an admin.
* **Money:**
  * **The driver earns the delivery fee**, with no commission on it.
  * The fee is what the buyer paid for that store's delivery, and at least the store's usual price for the province. When the buyer got free delivery, the seller pays the driver.
  * The fee comes out of the seller's earning (shown as "driver −$x").
* **Cash on delivery:** the driver collects what the buyer owes for those items.
  * The cash a driver holds shows on their page and in Admin → Drivers.
  * At `Store:DriverCashLimit` ($100) they can't take new jobs until they hand it in. An admin then clicks **Mark cash received**.
* **Driver payouts:** a delivered job can be paid out after `PayoutHoldDays`, once its cash has been handed in.
  * Drivers save a bank account and request a payout (Driver → Earnings & payouts). Admins pay it like a seller payout.

## Commission and seller payouts

* **Commission:** `Store:CommissionPercent` (10%) or a per-seller value set by an admin, frozen on each order line when the order is placed. Each line stores `CommissionRate`, `CommissionAmount` and `SellerEarning` (line total − seller-funded discount − commission).
* **When a sale is payable:** it is delivered, the buyer has paid, and `PayoutHoldDays` (7) have passed.
* **Seller:** sees *Available*, *Pending*, *Requested* and *Paid out*, saves a bank account, and requests a payout of everything available (at least `MinimumPayout`, one open request at a time).
* **Admin:** transfers the money outside the app, then **marks it paid** with the bank reference, or **rejects** it with a reason, which puts the sales back in the seller's balance. The seller is e-mailed either way.

## Wishlist

Buyers tap the **heart** on any product card or product page to save it (visitors are asked to log in first). The navbar heart shows how many are saved. **My wishlist** (`/Wishlist`) lists them with the current price, a green **"Price dropped from $…"** note when the price is lower than when it was saved, stock badges (out of stock, only a few left, no longer available), **Add to cart** (or **Choose size / colour** for products with options) and **Remove**. Up to 200 products per buyer.

## Returns after delivery

A buyer opens a delivered order and clicks **Return / problem** next to an item.

* **Who can ask:** the item is delivered, not more than `Store:ReturnDays` (7) days ago, not yet paid out to the seller, and has no open request. Several units can be returned separately (e.g. 1 of 2).
* **The request:** what is wrong (damaged, wrong item or option, not as described, parts missing, doesn't work, other), how many, a description, and up to 3 photos (JPG/PNG/WEBP, 5 MB each; required for damaged, wrong and missing parts). Photos are stored in `App_Data/returns` and only the buyer, that seller and admins can open them.
* **The store answers** within `Store:ReturnAnswerDays` (3):
  * **Accept, send it back:** with instructions (address or pick-up). When the item arrives the seller clicks **Item received** (and can put it back in stock); then the refund is made.
  * **Accept, refund now:** the buyer keeps the item.
  * **Refuse:** with a reason.
* **The marketplace decides** when the buyer asks: after a refusal, when the store hasn't answered in `ReturnAnswerDays`, or when an accepted item hasn't been confirmed as received within 3 × `ReturnAnswerDays`. The admin chooses refund after sending back, refund and keep, or no refund, with a note to both sides. Admins can also confirm that an item came back.
* **Money:** the refund is the part of what the buyer paid for those units (after coupons; **delivery fees are not refunded**). The store gives back its earning on those units and the marketplace gives back its commission (and pays its own coupon's share), so `refund = seller deduction + commission returned − marketplace coupon share`. Partial returns always add up exactly. On a paid order the amount is added to the order's **Refund due**, and the admin sends it and clicks **Mark refund sent** as for cancellations. On an unpaid cash-on-delivery order the buyer simply pays less.
* **Payouts:** an item with an open return is not paid out until the return is finished, and an item that was already paid out can no longer be returned through the site. **Keep `ReturnDays` at or below `PayoutHoldDays`** so buyers always have the full return period.
* Everyone is e-mailed (and told on Telegram, if connected) at each step. Sellers see the requests that need an answer on their dashboard; admins see disputed ones on theirs.

## Invoices and receipts

Every order has a printable invoice: **Invoice** on the buyer's order page (`/Orders/Invoice/{id}`), the admin order page, and **Packing slip / invoice** on the seller's order page (only that seller's items, so it can go in the parcel).

* Number `INV-<order number>`, order date, payment method and date, the buyer's delivery details, items grouped by store, coupons and discounts, delivery and total. A **PAID** / **UNPAID** / **CANCELLED** stamp, and refunds from returns as credit lines with the amount after refunds. A paid order is titled *Receipt*.
* Your company details come from `Store:InvoiceCompanyName`, `InvoiceAddress`, `InvoicePhone`, `InvoiceEmail`, `InvoiceTaxId` (VATTIN) and `InvoiceFooter`.
* **Print / Save as PDF** uses the browser's print window (choose *Save as PDF* as the printer). This is deliberate: server PDF libraries do not join Khmer letters correctly (subscript consonants and vowels come out broken), while the browser shapes Khmer and Chinese exactly as on screen. The page is laid out for A4 and hides buttons when printing.

## Export to Excel / CSV

Each list has an **Export** button with a date range (no dates = the last 31 days), **Excel (.xlsx)** and **CSV**:

| Where | File |
|---|---|
| Admin → Orders → **Export orders** | Excel with two sheets, *Orders* (buyer, recipient, province, payment, subtotal, discount, delivery, total, refund due, refunded) and *Order lines* (store, product, option, quantity, prices, each kind of discount, commission, delivery share, driver fee, seller earning, status, courier and tracking, returned quantity and refund, payout status). Uses the filters on the page. CSV gives one table at a time. |
| Admin → Orders → **Sales by store** | Per store: orders, items sold, sales, store discounts, marketplace coupons, commission, seller earnings, refunded, delivered sales. |
| Admin → Payouts / Returns → **Export** | Every payout (bank details, status, reference) / every return (reason, status, refund, amounts). |
| Seller → Orders → **Export my sales** | The seller's own lines only, with their earning and payout status (no buyer contact details). |
| Seller → Earnings → **Export payouts** | The seller's payout requests. |

Excel files have real numbers and dates, a bold frozen header row and filters. CSV files are UTF-8 with a BOM, so Excel shows Khmer and Chinese correctly. Text starting with `=`, `+`, `-` or `@` is written so spreadsheet programs never run it as a formula. Headers are in the user's language. At most 100,000 rows per file.

## Payment methods per store

On **Admin → Sellers → open the store → Store rules** the admin ticks which of the four methods (KHQR, card, cash on delivery, bank transfer) the store may take; all four by default. Under **Seller Center → Payment methods** the seller can switch off any allowed method, but never switch on one the admin did not allow. Checkout shows only the methods that every store in the cart takes (card and KHQR also need the payment provider set up). If the stores have nothing in common, the buyer is asked to order from each store separately. The server checks the method again when the order is placed and on the pay page.

## Support chat (marketplace ↔ sellers and drivers)

Sellers and drivers open **Chat with the marketplace** from their menu (or the Messages page). Admins answer under **Admin → Support chat**, a shared inbox with an unread badge and filters for sellers and drivers. Admins can also start a chat from a seller's or driver's page (**Message**). Any admin can answer. The member sees the answers as coming from **Marketplace**; admins see which colleague wrote each message. Text and voice messages work as in the buyer–seller chat and arrive live. The first message after a quiet spell of 10 minutes is also sent by e-mail (and Telegram, when connected). Support chats are not listed with the buyer–seller chats in **Admin → Chats**.

## Guide videos

Each role has a guide video in English, Khmer and Chinese (`wwwroot/guides/{seller|driver|buyer}-{en|km|zh}.mp4`). The page language picks the video; English is used when a language is missing.

- **Required:** sellers (no Seller Center until watched) and drivers (no jobs until watched) by default. Buyers are optional; the admin can require it, and then it is needed before checkout. Change this under **Admin → Settings → Guide videos**.
- **Can't be skipped:** the start button turns on only when the video has played to the end, and seeking ahead is undone. The server also checks that roughly the video's length has passed since the page was opened.
- **Admin:** see how many people watched and **who has not watched**, **replace** a video per language (MP4 up to 100 MB, saved in `wwwroot/uploads/guides`), go back to the original, and **ask everyone to watch again** (for example after replacing a video).
- Everyone can watch the guides again from **Guide videos** in the page footer. Admins see the watch status on each seller's and driver's page.
- The driver guide shows the app with on-screen captions and soft background music; it has no narration (the seller and buyer guides are narrated). To add a narrated version, upload it under **Admin → Settings → Guide videos**.

## Link previews (Facebook, Telegram, Messenger …)

When someone shares a link to the shop, the app shows a card with a picture, the title and a short text. Every page has Open Graph and Twitter tags:

- **Product:** the product photo, name, price and store, plus price and *in stock / out of stock* tags.
- **Store page** (`/Products?sellerId=…`): the store name, its description and a product photo.
- **Other pages:** a general text about the marketplace in the page language, with the default picture `wwwroot/img/share.png` (1200 × 630). Replace that file to use your own logo.

Facebook and Telegram fetch the page themselves, so the site must be on the internet with **`Store:PublicBaseUrl`** set to its `https://` address (picture links are made from it). Facebook keeps a copy of the card; after changing a product, refresh it with Facebook's *Sharing Debugger*.

## Back-in-stock alerts

On a product that is completely sold out, a logged-in buyer can press **Tell me when it's back in stock** (visitors are asked to log in). The buyer sees the products they wait for under **Wishlist → Waiting for stock** and can stop waiting there or on the product page. Sellers see **🔔 N waiting** next to the stock in their product list.

A background check runs every minute (`StockAlerts:IntervalSeconds`, 5–3600). When the product is visible and has stock again, by any route (the seller edits the stock, an order is cancelled, an item is returned), each waiting buyer gets one e-mail, and a Telegram message when connected, with the price and a **Buy now** button. Several products are put in one message. After the notice the buyer can sign up again if it sells out again. Up to 100 products per buyer.

## Driver ratings

After a delivery, the buyer can give the driver **1–5 stars** and a short comment (up to 500 characters) on the order page. Each delivery can be rated once, within 14 days. The average (one decimal) and the number of ratings appear in **Admin → Drivers** (list and driver page, with each comment) and on the driver's own **Jobs** page and history.

## Saved addresses

Buyers keep up to 10 delivery addresses under **My addresses** (account menu), each with a name such as *Home* or *Work*. One is the default.

- **Checkout** starts with the default address. Buttons above the form switch to another saved address (the form and the delivery fee update at once), or **New address** to type one.
- On a new address, tick **Save this address for next time** and give it a name. It is ticked by default on the first order. The same address is never saved twice.
- Deleting the default makes the next address the default.

## Delivery time

At checkout the buyer chooses **Any time**, **Morning (8:00–12:00)**, **Afternoon (12:00–17:00)** or **Evening (17:00–20:00)**. The choice is shown on the buyer's order page, the seller's order page, the packing slip and invoice, the new-order e-mail to the seller, the driver's job offer and accepted job, and in the order export. It is a wish, not a promise; the page says so. "Any time" is not shown.

## Report a product

On a product page a buyer can choose **Report this product**, pick a reason (fake or copied, wrong description or photos, not allowed to be sold, offensive, other) and add details (needed for "other"). Each buyer can report a product once, and at most 10 reports a day. The store is not told who reported.

Admins see the products under **Admin → Reported products** (menu badge = products waiting), most reported first, with every reason and comment:

- **Hide product** (with a reason for the store): the product is unlisted, the store gets an e-mail (and Telegram) with the reason, and the seller **can't list it again by themselves**. The seller sees "Hidden by the marketplace" and can use the support chat. An admin lists it again from **Admin → Products**.
- **Nothing wrong – dismiss:** the product stays listed.
- **Handled** tab: what was decided, by whom and when.

The same lock now applies when an admin unlists a product from **Admin → Products**.

## Sale prices

On the product form the seller can enter a **Sale price** and the **last day** of the sale (today up to 90 days ahead). The sale price must be lower than the price.

- Until midnight after the last day (server time), buyers pay the sale price everywhere: product cards (red price, old price crossed out, "-21%" badge), the product page (with "Sale ends …"), cart, coupons, checkout, the wishlist price-drop note and share previews. Price filters and price sorting use it too.
- An order placed during the sale keeps the sale price. After the end the normal price comes back by itself; a cart shows "Price changed from …".
- The home page shows **Deals – on sale now** (ending soonest first), and the catalogue has an **On sale** filter.
- Options with their own price keep that price; the sale replaces the product's main price.

## Staff roles (Team & access)

**Admin → Team & access** (full admins only) lists everyone in the admin team. A team member is either a **full admin** (everything, including this page and Settings) or staff with one or more areas:

| Area | Can use |
|---|---|
| Support | support chat, chats, returns, customers, sellers, drivers (approve / suspend, lock accounts, confirm e-mails), reported products |
| Finance | orders and refunds, payouts, coupons, driver cash, store commission, exports, seller and driver pages |
| Catalogue | products, categories, reviews, reported products, delivery fees and companies |

- **Add a team member** with a separate e-mail: they get a link to choose a password (it works for 2 hours; **Send password link** sends a new one), then set up two-step login like every admin.
- The menu shows only their areas, and every other admin page answers "Access denied". Store rules, two-step reset and Settings are for full admins only.
- Changes work **at once**: access is checked against the database on every page, not only at login. **Remove** takes away access straight away and locks the account (its history stays).
- You can't change or remove yourself, and there is always at least one full admin.
- Admin e-mails about support messages and disputed returns go to full admins and Support staff only.

## Map pin for the delivery address

At checkout the buyer can drop a pin on a map, drag it, or press **Use my location** (needs `https://`). The pin is optional.

- The pin is saved with the order and with the saved address, so the next checkout starts with it.
- The server keeps a pin only when it is inside Cambodia.
- The buyer's order page and the seller's order page show **Open in Google Maps**. The driver sees "The buyer pinned the location" on the job offer and gets **Directions** buttons to the buyer and to the store.
- Sellers pin their pickup point under **Seller Center → Store location**. New delivery jobs copy it.

The map uses Leaflet (in `wwwroot/lib/leaflet`, no API key) with OpenStreetMap pictures, set in `Store:MapTileUrl` and `Store:MapAttribution`. OpenStreetMap's free server is fine for a small shop. A busy shop should use a map-tile provider (for example MapTiler or Stadia Maps) and put its URL in `Store:MapTileUrl`. The Google Maps buttons are plain links and need no key.

See `docs/HOW-TO-ADD-FEATURES.md` for how these three features were built, step by step.


## Activity log

**Admin → Activity log** (full admins only) lists every change made in the admin pages: who did it, when, which page and button, which order/product/person, and the message they saw afterwards ("Refund sent.", "Settings saved." …). Changes that were refused are marked **Refused**. Filter by person, section, dates or text.

- It is written automatically for every form sent in the admin area, so new admin pages are logged without extra code. Chat messages are left out (they are kept in the chat itself).
- Passwords, security tokens and other secrets are never stored. Uploaded files are listed by name only.
- If writing the log ever fails, the admin's change still goes through and a warning is written to the server log.

## Home page banners

**Admin → Home page banners** (full admins and Catalogue staff): a heading, a line of text, an optional wide picture, and a button with a link. Several banners take turns at the top of the home page; smaller **Order** numbers come first. A banner can have a first and a last day; without days it shows until it is switched off. With no banner showing, the home page shows its normal welcome box. Links must be a page of this shop (starting with `/`) or an `https://` address. Up to 10 banners.

**Picture styles (A to E).** Each banner also has a **Style**: *Classic* (the wide picture above) or one of five that show several pictures together: **A** big plate (one big picture with small round ones, first 4 pictures), **B** photo strip with a card in the middle, **C** sliding panels (the one under the mouse opens wide), **D** scrapbook (tilted pictures), **E** round row with names. Save the banner, then add **2 to 6 pictures** on its edit page. Each picture has an optional title and text, and opens either a seller's product (type the **product number**, the number at the end of the product page address) or any shop page / `https://` address. A style A to E banner is only shown while it has at least 2 pictures, and a picture for a product buyers cannot see (unlisted, not approved, seller not approved) is left out. Styles A, D and E can have a **background picture** (sharp, soft blur or very blurred with a stronger tint, so the words stay easy to read). Banners made before this keep the *Classic* style and look as they did. **Seller requests.** In the Seller Center, **Promote my products** lets an approved store ask for its listed products to be shown in a banner on the home page: tick up to 4 products in **one request** (each can have its own picture; without one the product photo is copied), add a short note. Up to 3 requests can wait at once, a product can wait in one request only, and a waiting request can be cancelled. Admin → **Banner requests** (Catalogue staff) shows the waiting requests: **Approve** adds all the products to a chosen picture-style banner that has room for all of them (each opens its product), or **Reject** with a reason the seller sees. Both sides get an e-mail. If the banner or a picture is removed later, the request shows as *Finished*.

**Banner fee.** Admin → Settings → **Banner requests** sets a fee per product (default $0 = free). The seller is shown the fee before sending; the admin sees it in the fee box when approving and can lower or waive it for that request. The fee is taken off the seller's next payout (Seller → Earnings shows it, Admin → Payouts lists it as a line); if that payout is rejected, the fee waits for the next one. A fee never makes a payout negative. **Views and clicks.** The home page tells the shop once per visit when a banner is on screen (a small background request, no cookie, nothing personal; search engines and link checkers are not counted). Every banner picture and button opens through `/b/go/...`, which counts the click and then sends the visitor to the product or page. Admin → Home page banners → **Banner results** shows views, clicks and click rate for each banner and picture over 7/30/90 days (UTC days), plus a table per store. Sellers see their own products' numbers (last 30 days) at the bottom of **Promote my products**. Numbers stay when a picture or product is removed later and go when the banner itself is deleted. The "seen" note is limited to 60 per minute per IP address (`RateLimits:Banners`).

## Flash sales

**Admin → Flash sales** creates a marketplace-wide sale with a countdown, e.g. "Khmer New Year sale – 3 days, 30% off" (5–90 %, at most 14 days).

- All approved stores get an e-mail. Under **Seller Center → Flash sales** they tick which products join. A joined product's sale price is the price minus the campaign's %, and it is on sale only between the start and the end.
- A product is in one flash sale at a time. Joining replaces the store's own sale price. While a product is in a flash sale, its own sale fields are locked, and a new price is followed automatically.
- Stores can take a product out until the sale starts. The admin can take any product out, change the % or times (joined products follow), or delete the campaign (products go back to the normal price).
- Buyers see the running sale (or one starting within a week) on the home page with a countdown, a ⚡ badge and countdown on the product page, and a sale page at `/Products?flashSaleId=…`.

## Search

- **Suggestions while typing** under the search box: products with picture and price, stores and categories. Use the arrow keys and Enter, or click.
- **Every word counts, in any order**: "backpack laptop" or "techhub charger" match the product name, description, store or category.
- **Typos**: when nothing is found, the shop looks for close words in the catalogue ("bakpack" → "backpack") and shows those results, with a link to search only for the exact words.
- **Customers also bought** on product pages: products other buyers ordered together with this one (cancelled orders don't count). "More in this category" fills the rest.

## Install on Windows with a double-click (OnlineStore-Setup.exe)

GitHub builds **OnlineStore-Setup.exe** (Actions > Build the Windows package > Artifacts > OnlineStore-Setup). It turns on IIS, installs the .NET 10 Hosting Bundle,
creates the database (the site logs in with its own Windows account, no database password) and installs the website. Running it again updates the site and keeps
settings, photos and data. The same job tries it on a clean Windows machine in GitHub (install, update, uninstall). Guide: `deploy/SETUP-EXE-GUIDE.md`.

## Loyalty points and invite rewards

Set under **Admin → Settings → Loyalty points and invite rewards** (defaults: 1 point per $1, 100 points = $1 off, points pay up to 50 % of the items, invite bonus 500 points each after a first order of at least $10).

- Buyers earn points when items are **delivered**, on what they paid for the items (after discounts, without delivery).
- At checkout they tick **Use my points**. The discount is paid by the marketplace like a marketplace coupon, so **stores still earn their full price and commission is unchanged**.
- If the order (or an item) is cancelled, the points used come back. When an item is refunded after a return, the points it earned are taken back.
- **My points** (buyer menu) shows the balance, what it is worth, the history, and the buyer's invite link (`/Account/Register?ref=CODE`) with a Copy button. When a friend signs up with the link (also with Google/Facebook, within 30 days) and receives a first order big enough, both get the bonus once, by e-mail too.
- Finance staff can add or take away points on a customer's page, with a reason the buyer sees (logged in the activity log). Switching loyalty off hides points at checkout; balances are kept.
- Points are handled in the background every minute (`Loyalty:IntervalSeconds`).


### Invite a seller or a driver (money bonus)

Sellers and drivers have an **Invite a seller or a driver** card on their **Earnings** page with two links (`/Account/Register?seller=true&ref=CODE` and `...?driver=true&ref=CODE`).
When the new seller's **first sale** (at least the "smallest first order" amount) or the new driver's **first delivery** is already payable
(delivered, paid, past the holding period, no open return, cash handed in, and not bought by the inviter or the new partner themself),
**both get the bonus once, in money**, added to their next payout (shown in the admin payout details as "Invite bonus").
A buyer who invited a seller or driver gets invite points instead (buyers have no payouts).
Set the two amounts under **Admin → Settings → Loyalty points and invite rewards** (new installs: $5 for a seller, $3 for a driver; sites that already existed start at **$0 = off** until you set them).

## Store games (lucky draw and prize wheel)

Stores can thank their buyers with a game. Sellers open **Seller Center → Games & prizes** and choose:

- **Lucky draw**: every delivered order in the game's dates is one entry. When the last day ends (midnight), the winners are picked at random. A buyer wins at most once. Up to 50 winners.
- **Prize wheel**: every delivered order gives the buyer one spin under **My games** (buyer menu, with a badge for spins waiting). Each slot has a "chance" (1–100) and a "how many" limit; a prize that is all given away can't come up any more. A wheel needs at least one "Try again" slot. Spins can be used up to 7 days after the last day.

Prizes: % coupon, $ coupon, free delivery (a $ coupon "up to $X"), loyalty points, or a free product (one of the store's products without options). Coupons are **personal** codes for that store only (`Coupon.OnlyForUserId`), one use, valid 30 days. A free product is sent as a **$0 order** to the address of the winning order, so it shows in the seller's orders to pack and send; if it is sold out by then, the winner gets a coupon worth the product instead.

Who pays: coupons, free delivery and free products are paid by the **store**. Points prizes are paid by the **marketplace** when the buyer uses them (the approval page says so).

Every new or changed game waits for **Admin → Store games** (Catalogue staff). The admin can approve, reject with a reason (the seller can fix it and send it again), or stop a running game with a reason. Every step is e-mailed and in the activity log. Buyers see running games on the store page, the product page and a public game page (`/Games/Details/{id}`) with the rules, a countdown and the winners (names shortened, e.g. "S*** C."). Entries, spins and draws are handled in the background every minute (`Giveaways:IntervalSeconds`).

## Product approval

A new product from a store is **not shown to buyers** until the marketplace approves it. The seller sees "Waiting for approval" in **Seller Center → Products** and gets an e-mail when it is checked. Staff with the Catalogue role open **Admin → Products to approve** (with a badge for how many are waiting), look at the photos, price and description, and click **Approve** or write why it is **not approved**. A product that is not approved goes back to the seller with the reason; when they fix it and save, it is checked again. Products that were on sale before the update stay on sale. Switch approval off under **Admin → Settings → New products and cart reminders** (then new products are shown straight away, as before).

## Product questions and answers

Buyers can ask a question on a product page (5–500 characters, at most 5 a day). The store gets an e-mail and a badge on **Seller Center → Questions from buyers**, and answers there. Answers are shown on the product page for everyone (the buyer's name is shortened) and the buyer gets an e-mail. Questions that are not answered yet are only shown to the buyer who asked. Support or Catalogue staff can hide a rude or off-topic question under **Admin → Product questions** (and show it again).

## Cart reminder e-mails

When a buyer leaves items in the cart and does not order, they get **one** reminder e-mail after a set time (default 24 hours, 1–168, under **Admin → Settings → New products and cart reminders**). Carts older than 7 days are not reminded. If the buyer changes the cart again later, one more reminder can be sent. Each store can add a coupon under **Seller Center → Cart reminder** (0–30% off): the buyer gets a personal code for that store's items, one use, valid 3 days, at most once per store in 30 days; the store pays for it. Buyers can switch these e-mails off in **My Profile**. The check runs every 5 minutes (`CartReminders:IntervalSeconds`).

## Prices in Riel

Buyers see the price in Riel under the $ price, for example "≈ 163,600 ៛", on product cards, the product page (it follows the option chosen), the cart, checkout and their orders. It is rounded to 100 Riel and is only a guide: orders are still charged in US dollars. The admin types in the rate (default 4,100 Riel for $1, from 1,000 to 10,000) under **Admin → Settings → Prices in Riel**, or switches it off there. There is no live rate service, so update the rate when the market rate changes.

## You looked at these (recently viewed)

The home page and the product page show the last products a visitor opened (up to 8, newest first; the product page leaves out the product being shown). It works for guests and buyers alike. The list is kept in a cookie in the visitor's own browser (`recently-viewed`, 30 days, nothing stored on the server), so it is separate on each phone or computer. Products that are no longer on sale are left out. "Clear this list" empties it.

## Store holiday

A seller going away opens **Seller Center → Store holiday** and chooses the first and last closed day (up to 60 days), with an optional note for buyers. While the store is closed, buyers still see its products and can save them to the wishlist, but can't add them to the cart or check out; the product page, store page and product cards show "On holiday until …" and when they can order again. Items already in a cart are marked and must be removed (or wait) before checkout. The store opens again **by itself** the day after the last day, or straight away with "Open my store now". Orders the store already has still need to be sent. Cart reminder coupons are not given for a closed store.

## Follow a store

Buyers click **Follow** on a store page (or next to "Sold by" on a product page). The store page shows how many followers it has, and so does the seller's dashboard. Followers get an e-mail "News from {store}" when the store has **new products** (after approval, if approval is on) or **starts a sale** (its own sale price or a flash sale), with the products and prices. One e-mail per store a day at most, so a store adding ten products sends one e-mail. Nothing is sent while the store is on holiday; the news waits until it opens. Buyers see and stop their follows under **Stores I follow** (buyer menu) or with the **Following** button. The check runs every 15 minutes (`ShopperAlerts:IntervalSeconds`).

## Price-drop e-mails

When a product in a buyer's wishlist gets at least **5% cheaper** than the price they last heard of (the price when they saved it, or the price in the last e-mail), they get an e-mail "Price dropped: {product} – now $X (was $Y)". Several drops at once go in one e-mail. The same price is never sent twice, and a small drop after an e-mail is not sent. It covers sale prices, flash sales and price changes. Buyers can switch it off in **My Profile**. It runs with the store news check above.

## Buy again

Every order in **My orders** and on the order page has a **Buy again** button. It puts the same products, options and quantities in the cart and opens the cart. Items that are sold out, no longer sold, from a store on holiday, or whose option is gone are skipped, and the message says which and why. When fewer are in stock than in the order, what is left is added and the message says so.

## Popular right now (home page)
The home page has a **Popular right now** row of up to 8 products. **Admin picks come first**: in **Admin → All products**, click the star on a product (click again to take it off). The product picked last is shown first. If fewer than 8 are picked, the **best sellers** fill the rest (most units sold, cancelled lines not counted; a product with no sales is never shown as a best seller). Only listed, in-stock products of approved stores are shown, and only products that are on sale can be picked. Migration `FeaturedProducts` adds `Products.FeaturedAtUtc` (empty = not picked). The Staff role **Catalogue** can pick products. "View all" opens the shop sorted by *Best selling*.

## Search engines (Google, Bing …)
* **`/sitemap.xml`** lists the home page, the shop, each category, each store and every product that buyers can see (listed, approved, store approved). It is built live and kept for one hour. **`/robots.txt`** points to it and tells search engines to stay out of the signed-in pages (Admin, Seller, Driver, Cart, Checkout, Account, Orders, Pay …). Those pages also send `X-Robots-Tag: noindex`.
* Every page has one **canonical address** (search words, sorting and filters are left out, so they are not counted as separate pages). Product pages carry **schema.org Product** data (price, in stock, stars) and the home page carries a **WebSite** search box.
* Set **`Store:PublicBaseUrl`** to the real `https://` address so the sitemap and canonical links use it. After going live, add the site in **Google Search Console** and submit `https://your-address/sitemap.xml`.

## Install on the phone (web app)
Buyers can add the shop to their phone's home screen and open it like an app (no app store).
* **`/manifest.webmanifest`** gives the app its name (`Store:StoreName`), colours and icons (`wwwroot/img/icon-*.png`; replace them to use your own logo: 192×192, 512×512 and a 512×512 "maskable" one with extra margin).
* **Android / Chrome:** an **Install the app** link appears in the page footer when the browser allows it. **iPhone / Safari:** Share → *Add to Home Screen*.
* **`/sw.js`** (service worker): pages always come from the internet and are **never stored** (they hold carts, orders and chat). If the phone is offline, people see `/offline.html` (English, Khmer and Chinese) with a *Try again* button. CSS, scripts, icons and up to 80 product photos are kept for speed. Forms, payments, chat and videos are never touched. To clear everyone's old copies after changing these files, change `CACHE_VERSION` in `sw.js`.
* Installing needs **HTTPS** (or `localhost`).

## Monitoring (health check and error alerts)
* **`/health`** answers `{"status":"Healthy","checks":{"database":"Healthy","disk":"Healthy"}}`. It checks the database and the free disk space. HTTP **200** when Healthy or Degraded (disk getting low) and **503** when something is Unhealthy (database down, disk almost full). It shows no details, so it is safe to leave public. **`/health/live`** only says the site is running (no checks).
* **Uptime monitor:** add `https://your-address/health` to a free service such as UptimeRobot or Better Stack, check every 1–5 minutes, and have it e-mail or message you when it is not 200. Use *keyword* checking for `"Healthy"` if you also want to hear about a slow, low-disk (Degraded) site.
* **Error alerts:** when a page crashes with an unexpected error, the **full admins** (not the Support / Finance / Catalogue staff) get an e-mail and a Telegram message with the kind of error, the place in the code and the page (no query string and no error text, which can hold personal data). The details are in the site's log. The same error is sent once per `MinutesBetweenSameAlert` (15) and never more than `MaxAlertsPerHour` (6) in all, so a broken page cannot flood anyone. A visitor closing a page is not an error. Add other addresses, such as the developer's, in `Monitoring:AlertEmails`. Turn it off with `Monitoring:ErrorAlerts` = `false`. Admin e-mail needs the `Email` section; Telegram needs the admin to have linked their Telegram.
* `Monitoring:MinFreeDiskMb` (1024): below this the disk check is *Degraded*, below a third of it *Unhealthy*.

## Live driver tracking (where is my driver?)
* **Driver:** on **Delivery jobs** there is a *Share my live location with buyers* card. The driver taps **Share my location** (the phone asks permission the first time). While a delivery is **on the way to the buyer** (picked up, not yet delivered), the phone sends its position every 8 seconds. Going to the store is not shared. The page must stay open with the screen on (phones pause web pages in the background; the screen is kept awake while sharing).
* **Buyer:** the order page shows **Where is my driver?** with a map, the driver, the delivery pin, the distance in a straight line and "Updated N s ago". It moves live (SignalR) and also checks every 15 seconds, so it keeps working if the live connection drops. With several stores in one order, each driver on the way is shown.
* **Privacy:** location is never written to the database. Only the **latest** position of each delivery is kept **in memory**, and it is dropped after **2 minutes** without an update, and it is not shown once the job is delivered or cancelled. Only the **buyer of that order** can see it (a buyer asking for another order gets an empty answer). Positions outside Cambodia and updates faster than every 3 seconds are ignored. The driver can stop sharing at any time.
* `Store:DriverTracking` (`true`) switches the whole feature off (the card and the map disappear).
* Not included: a road route or arrival time (the map shows a straight-line distance), and a history of where the driver went.
* Because the position lives in the server's memory, a restart of the site clears it and drivers' phones simply send the next one. For more than one web server, move it to a shared store.
* Browser check of the two scripts (real Leaflet, fake GPS, no database): `cd tests/e2e/driver-tracking && node run.js`.

## Privacy Policy, Terms of Use and e-mail unsubscribe
* **`/privacy` and `/terms`** (English, Khmer, Chinese) are linked in the footer and in the sitemap. They are written to match what the shop does, but they are a **starting template, not legal advice**: have a lawyer check them, fix anything that does not fit your business (company name, how long you keep data, age limit, law), and change `Legal.Version` in `Helpers/Legal.cs` to the new date. Admins see a reminder on both pages. Put your contact e-mail in **`Store:ContactEmail`** (the phone and address come from `Store:InvoicePhone` / `InvoiceAddress`). Use `https://your-address/privacy` as the privacy policy address when you set up Google and Facebook sign-in.
* **"I agree to the Terms of Use and the Privacy Policy"** is a required box on e-mail, Google / Facebook and phone sign-up. The time and the wording date are saved on the account (`TermsAcceptedAtUtc`, `TermsVersion`; empty for accounts made before). Existing users are not asked again.
* **Unsubscribe links:** cart reminder, price-drop and store-news e-mails end with *Unsubscribe from these e-mails* and carry the `List-Unsubscribe` headers, so Gmail, Outlook and Yahoo show their own *Unsubscribe* button. The link (`/unsubscribe/<signed token>`) needs no log-in: opening it only asks "are you sure?" (mail scanners open links), and the button, or the mail program's one-click POST, switches that kind off: cart reminders and price alerts (the same switches as in *My Profile*) or following that store. Order, payment, delivery, return and security e-mails never have one. The link is only added when `Store:PublicBaseUrl` is set. Tokens do not expire but stop working if `App_Data\keys` is lost.

## Speed: browser caching of files
Files in `wwwroot` are now kept by browsers instead of being asked for on every visit (`Helpers/StaticFileCache.cs`):

| Files | Browsers keep them |
|---|---|
| `/css` and `/js` opened with `?v=…` (the pages add it automatically, and it changes whenever the file changes) | 1 year |
| `/lib` (jQuery, Bootstrap, Leaflet …) | 7 days |
| `/uploads` (product photos, random names: a new photo is a new address) | 30 days |
| `/img`, `favicon.ico` | 1 day |
| `/guides` (the admin can replace a video under the same name) | 1 hour |
| `/sw.js`, `/offline.html`, and `/css` / `/js` without `?v=` | must be checked every time (answered "not changed" when they are the same) |

After you change a file in `wwwroot/css` or `wwwroot/js`, nothing else is needed: its `?v=` changes and visitors get the new one at once. Add `asp-append-version="true"` to any new `<script>` or `<link>` of your own files.

## Behind Cloudflare or another proxy
If visitors reach the shop through Cloudflare, a load balancer or a reverse proxy, the server only sees the proxy's address. Then the request limits (log-in tries, sign-ups, SMS codes) count all visitors together, the activity log shows the proxy's address, and HTTPS is not recognised. Switch on the **`Proxy`** section:

```json
"Proxy": { "Enabled": true, "Preset": "Cloudflare" }
```
* **`Preset: "Cloudflare"`** trusts Cloudflare's published address ranges (built in, see https://www.cloudflare.com/ips/) and reads the visitor from `CF-Connecting-IP`. Add newer ranges in `KnownNetworks` if Cloudflare publishes any.
* **Another proxy:** list it in `KnownProxies` (`["10.0.0.5"]`) or `KnownNetworks` (`["10.0.0.0/24"]`), and set `ForwardedForHeader` if it does not use `X-Forwarded-For` (for example `X-Real-IP`). With `Enabled` and nothing listed, only a proxy on the same computer (loopback) is trusted.
* **Why the list matters:** the address in a header can be written by anyone. It is only believed when the connection really comes from one of your proxies, so a visitor cannot fake an address to get past the request limits. Mistyped entries are skipped with a `warn:` line in the log, and never stop the site.
* It is applied first in the request pipeline, so HSTS, the HTTPS redirect, the request limits and the logs all see the real visitor and `https`.
* Also set `Store:PublicBaseUrl` to your `https://` address (sitemap, links in e-mails and canonical links use it).
* Check: after switching on, open the site from your phone, then look at *Admin → Activity log* (or the `IpAddress` of a new entry): it should show your address, not Cloudflare's.

## Top menu bar: pinned or hidden while scrolling (admin setting)
**Admin → Settings → Top menu bar** (full admins only) sets how the menu bar behaves when a visitor scrolls down. The choice is saved in the database and shows on every page within a minute (no restart):

| Setting | What visitors see |
|---|---|
| **Keep the menu bar pinned at the top** (default) | The bar stays at the top of the screen while scrolling. |
| **Hide it when scrolling down and show it again when scrolling up** | More room to read on a phone. The bar stays while the folded menu is open, a menu is dropped down, or the search box has the cursor, and is never hidden near the top of the page. |
| **Do not pin it** | The bar scrolls away with the page, as before. |

**Applies to** can limit this to *phones and small tablets* (screens narrower than 992 px, where the menu is folded), *computers and large tablets*, or *all screens*; on the other screens the bar scrolls away as usual.
* It applies to every page, including the seller, driver and admin areas. Dialogs and pop-up notices stay above the bar, and links to `#sections` (for example "questions" on a product page) are scrolled so the section is not hidden under it, even when the bar is taller than usual.
* Technical: the choice becomes classes on `<html>` (`nav-pin`, `nav-pin-phones`, `nav-pin-computers`, `nav-autohide`); the CSS is in `wwwroot/css/site.css` and the script in `wwwroot/js/menu-bar.js`. If the database cannot be read (the error page), the defaults are used. Migration `MenuBarSetting` adds two columns, and existing shops start as *pinned on all screens*.
* Browser check of all modes on a computer and phone screen (23 checks, real Bootstrap and site CSS, no database): `cd tests/e2e/menu-bar && node run.js`.

## Download my data and delete my account
**My Profile → Your data** (`/my-data`) lets every signed-in person take their data or leave. Both need the **password again**; an account that only uses Google or Facebook has no password, so the page asks it to choose one first with *Forgot password*.

* **Download my data:** one ZIP with `my-data.json` (account, saved addresses, orders with items and the delivery details, returns, reviews, questions, messages the person wrote, loyalty points, store and sales data for sellers, deliveries and payouts for drivers) plus their own files (voice messages, return photos, a driver's ID photo). Other people's messages and details are never included (a store's chat replies say "A buyer", not the buyer's name). Passwords and the authenticator key are not exported.
* **Delete my account:** needs the password, a ticked box and the word `DELETE`. A marketplace cannot simply delete a person (orders, payments and payouts must be kept, and other people's orders and chats point to the account), so the account is **erased, not removed**:
  * **Gone:** name, e-mail, phone, login phone, address, province, map pins, Telegram link, bank details, vehicle, ID photo, roles, Google / Facebook links, two-step login, saved addresses, wishlist, stock alerts, follows, cart, points, questions, reports, personal coupons, the text of their messages, reviews and return descriptions, voice messages and return photos. The login is locked for good and the e-mail address and phone can be used for a new account.
  * **Kept, without the name:** orders (recipient name, phone, address, notes and map pin are blanked), payments, payouts (bank details blanked), reviews' star ratings, the other person's side of a chat. They show as *Deleted user*. A deleted store's products are hidden and its games cancelled.
  * **Refused while something is open:** an order not delivered or cancelled, a return in progress, a refund still to be sent, a store with items to ship or money owed, a driver with a delivery in progress, cash in hand or fees owed. The page lists exactly what to finish first. **Administrators** cannot delete themselves here (another admin must remove the role first).
  * A goodbye e-mail goes to the old address, and `Deleted` shows on the person's page in the admin area.
* **Admins:** *Admin → person → Delete account (erase data)* (full admins) does the same for someone who asked the marketplace to do it, with the same refusals. Check who is asking first. The action is written to the activity log.
* The *Privacy Policy* describes all of this. Migration `AccountDeletion` adds `AspNetUsers.DeletedAtUtc`.

## Automatic backups
`deploy/backup/` has PowerShell scripts for Windows Server (full steps in [deploy/DEPLOY-WINDOWS.md](deploy/DEPLOY-WINDOWS.md#backups)):
* **`Register-BackupTask.ps1`** sets up a nightly task (02:30), locks the folders to Administrators, runs a first backup and tells you if it worked. **`Backup-OnlineStore.ps1`** makes one set per night: `database.bak` (checked with `RESTORE VERIFYONLY`), `files.zip` (`App_Data` with the encryption keys, voice messages, return photos, ID photos; product photos; settings) and a `manifest.json` with SHA-256 checksums. It removes sets older than 14 days (the newest 3 are always kept), can copy each set to `-OffsiteFolder` (checksums checked again there) and never leaves a half-made set behind.
* **`Restore-OnlineStore.ps1`** checks the checksums, asks you to type `RESTORE`, makes a safety backup first, stops the site, restores the database and files, starts the site and checks `/health`.
* **The site watches the backups.** The script writes `App_Data/backup-status.json`; the **Admin dashboard** (full admins) shows green / yellow / red, `/health` has a `backup` check (*Degraded* after `Backup:MaxAgeHours` = 36, *Unhealthy* after `CriticalAgeHours` = 72), and the admins get an e-mail (once a day) when no good backup was made for too long. Before backups are set up the dashboard says so; `/health` stays quiet.
* The scripts are tested end to end without SQL Server (a stand-in writes the `.bak`) by `pwsh deploy/backup/Test-BackupLib.ps1`, which GitHub runs on every push: rotation, failure paths, a damaged backup, a leftover lock, a hostile ZIP, restore and a restore onto a new server.
* **Privacy:** a deleted account (*My Profile > Your data*) disappears from backups when the sets that contain it are removed (14 days by default). The Privacy Policy says so.

## Push notifications (phones and browsers)
Notifications that appear on the phone or computer **even when the shop is closed**, for order updates, messages and (for drivers) new deliveries. They use the browsers' standard Web Push (Chrome, Edge and Firefox on phones and computers; Safari on Mac and, from iOS 16.4, on iPhone and iPad). On **iPhone and iPad** the shop must first be added to the Home Screen (*Share, Add to Home Screen*) and opened from there. Only Chromium has been tried in testing (see below), so please try your own phones.
* **Turning on:** *My Profile > Notifications on this device* (drivers also see it on *Delivery jobs*): **Turn on notifications**, allow the question, done. It is per device; *Send a test notification* shows that it works. Nothing is turned on without the person tapping.
* **What is sent:** every order, payment, shipping, delivery, return, payout and review notice that also goes by e-mail (the same text, in the person's language, a tap opens the right page); **chat messages** from a store or buyer (a new message in the same chat replaces the one before it); **new delivery jobs** for approved drivers who are **online** in the province (only the seller's favourite driver while an offer to them lasts). Not sent: reminders, price drops and store news (marketing), password and security links.
* **Nothing to set up.** The shop makes the keys that identify it to the push services the first time they are needed and keeps them in `App_Data\push-vapid.json` (part of the backup). **Do not delete that file**: every device would have to turn notifications on again. Set `Store:ContactEmail` (or `Push:Subject`): push services want a way to contact you. `Push:Enabled` = `false` switches the feature off.
* **Security and privacy:** the message is encrypted for the device (RFC 8291), so the push services (Google, Apple, Mozilla, Microsoft) cannot read it; it is signed with the shop's key (VAPID, RFC 8292). A device address is only accepted if it belongs to a known push service (`Push:AllowedHosts` adds more), because the server calls it: this stops anyone from making the server call an internal address. A notification can only open a page of this shop. A device that is gone (the person removed it) is deleted automatically; a person can only turn off devices of their own account; deleting an account removes its devices; the data download lists them (without the keys). The Privacy Policy says so.
* The service worker (`wwwroot/sw.js`) shows the notification (always, because Safari cancels a subscription that gets a push and shows nothing) and opens the page on a tap.
* Tests: the notification is decrypted the way a phone does it and its signature is checked (`tests/OnlineStore.Tests`); `node tests/e2e/push/sw-handlers.js` (no packages) checks the service worker's handlers, and `cd tests/e2e/push && node run.js` checks the page and delivers a real push message to the real service worker in Chromium.

## Pre-orders
A seller can sell a product **before it is in stock**: in the product form tick **Pre-order**, choose the day it is expected (from tomorrow, up to 180 days ahead) and enter in **Stock** how many pre-orders to accept.
* Buyers see a **Pre-order** badge and "expected on <day>", pay in full when they order (any payment method), and can cancel until it ships, exactly like a normal order. The accepted quantity is used up like stock, so a pre-order can't be oversold.
* The seller **cannot ship (or ask for a driver) before the day**; the order page says so. Other items in the same order can go at once. The day is copied onto the order line, so changing the product later does not change orders already placed.
* From the expected day the product is an ordinary product; the seller sets the real stock and unticks pre-order. Search engines are told it is a pre-order (`schema.org/PreOrder`).
* Not included: a "ships by" promise with automatic cancel if the seller is late, and pre-order deposits (buyers always pay in full).

## Bundles ("buy together and save")
*Seller Center > Bundles.* A seller offers several of their own products together at one price (for example a charger + a backpack for $30 instead of $37). Two to six different products, one to ten of each; products with options (size, colour) can't be in a bundle yet.
* **A bundle is a discount rule, not a new product.** Buyers see it on the product pages (*Buy together and save*, **Add all to cart**, all or nothing). Whenever the cart holds every item of a bundle, the discount is taken off automatically, also when the items were added one by one. With two sets in the cart, two sets are discounted; extra units are at full price. One unit is never used by two bundles (the one that saves most goes first).
* The order has the **normal lines of each product**, so stock, shipping, returns and payouts work as always. The discount is spread over the lines of the set to the cent and is **paid by the seller** (commission is taken on what the seller really sells for), like the seller's own coupons. Marketplace and store coupons and points work on the price after the bundle discount.
* A bundle only gives a discount while it is really cheaper than the items at today's prices (a sale on the items can make it worth nothing). Turning a bundle off or deleting it does not change orders already placed.
* Limits: if the seller cancels one item of a placed order, or a buyer returns one, the other items keep their share of the discount, and the cancelled / returned item is refunded what it really cost after its share.

## Gift cards
A marketplace gift card is a code worth money (`GC-XXXX-XXXX-XXXX-XXXX`) that pays for any order in any store.
* **Money rules:** the marketplace funds it, so **stores are paid in full** (a gift card is a payment, not a discount: commission and earnings don't change). It is valid for 12 months (admin can choose 1-36 when making one), and what is not used **stays on the card**. A card is worth $5 to $500. Codes are 16 random letters/digits (about 79 bits) that can't be mixed up (no 0/O/1/I/L), so they can't be guessed; they are stored as they are (like coupon codes).
* **Buying:** *Account menu > Gift cards.* The buyer enters an amount, optionally the receiver's name, e-mail and a message, transfers the money by **bank transfer** and enters the transfer reference. The admin sees it in *Admin > Gift cards > Bought online*, confirms when the money arrived (the card is made and e-mailed to the receiver, the buyer gets a copy of the code) or declines with a reason (the buyer is e-mailed). A second click can never make a second card. At most 5 purchases can wait per buyer.
* **Admin:** *Admin > Gift cards:* make a card by hand (promotions, goodwill, counter sales), search by code / name / e-mail, see the history of each card, **void** one (lost or made by mistake; the balance is taken off), and the total value on active cards, which is what the marketplace still owes in shopping.
* **Paying:** a *Gift card* box on the checkout page (with a **Check** button that shows the balance). The card pays first and the buyer pays the rest by the chosen method (cash on delivery, bank transfer, card or KHQR: the card/KHQR gateway is only asked for the rest). If the card covers everything, the order is paid at once (payment method *Gift card*). One card per order.
* **Cancellations and returns:** the value goes back **onto the card, not to cash**. Paid orders: the card gets its part back first, only what goes beyond it is refunded in money (also for cancelled items, seller discounts after payment and refunded returns). Orders not paid yet: the buyer simply owes less money first, and the card only gets back what goes beyond that. A card that expired meanwhile gets 30 more days. The order page and e-mails show *Paid with gift card* and *Left to pay*.
* **Privacy:** deleting an account erases the receiver's name/e-mail and message on cards and purchases the person made; the data download lists the purchases.
* **Not included:** paying for a gift card **online with card or KHQR** (those payments are tied to orders, so gift cards are bought by bank transfer for now), buying a gift card with a gift card, using two cards on one order, a gift card line on the PDF invoice (the total is right; the invoice does not list the card), and e-mail reminders before a card expires. A voided card that still has an open order gets its part back onto the (voided) card, which an admin then has to settle by hand.

## Charity
*Menu: Charity (everyone), Account > My gifts, Admin > Charity.* The administrator makes campaigns; signed-in people give money or supplies.
* **Campaigns (admin only):** title, summary, story, an optional money goal, an optional list of supplies needed, optional first / last day, published or hidden. The page shows a progress bar, how many people took part, news posted by the team, and a public thank-you list. A campaign with gifts can be hidden but not deleted. There are no campaign photos yet.
* **One form for money and supplies:** the campaign page has a single *Give* form with an optional *Money* part and an optional *Supplies* part, so a person can give one or both at once. At least one is needed; a part left empty is simply not given; if either part has a problem **nothing** is saved. Both are saved as **two gifts** (the message and the anonymous choice are shared), so the administrator confirms the money when it reaches the bank and the supplies when they arrive, and each gets its own receipt. Two gifts need room for two in the person's 10 waiting gifts.
* **Money rules:** login required. The person enters an amount ($1 to $10,000) and the reference of a **bank transfer to the shop's one bank account** (the same account as for bank-transfer orders and gift cards: `Store:BankName`, `Store:BankAccountName`, `Store:BankAccountNumber` in `appsettings.Production.json`; **change them before you collect money**). It is *waiting* and does **not** count until the administrator marks it **Received** (and can correct the amount to what really arrived); then the donor gets an **e-mail receipt**. Or the administrator declines it with a reason (e-mailed).
* **Giving supplies:** what they give (for example "rice, 20 kg"), "I will bring them" or "Please collect them" (address needed), a phone number. The administrator marks it received and can write what really came (it goes on the receipt) or declines it.
* **Participants (admin):** *Admin > Charity > Participants* lists everyone with name, e-mail, phone, gift, status and date; search, filter (status, money / supplies), totals, and **Export (CSV)** (cells that start with `=`, `+`, `-` or `@` are neutralised so a spreadsheet can't run them). The administrator always sees who gave, even when the donor chose to be **anonymous on the public list** (then the list shows "Anonymous", no message).
* **Safety:** at most 10 gifts waiting per person, form posts are rate limited, the dates are checked (the last day still counts).
* **Privacy:** deleting an account erases the phone, address and message of its gifts and makes them anonymous; the gift stays in the totals. The data download lists them. The Privacy Policy says so.
* **Not included:** paying online by card or KHQR (online payments are tied to orders; gifts are by bank transfer), a numbered official donation receipt (the e-mail is a thank-you receipt, not a tax document: ask your accountant whether you need one), recurring gifts, a donate-at-checkout round-up, campaign photos, and legal registration of the charity: please check what applies to collecting money.

## Security
Reviewed in December 2026: see **`docs/SECURITY-REVIEW.md`** (what was checked, what was found and fixed, what is left, and what to do before going live). The attacks are tests that run on every change in GitHub (`tests/e2e/site/security.js`, `tests/e2e/site/security-production.js`, `SecurityTests.cs`). A live site refuses to start without its own `Seed:AdminPassword`; demo data is off by default outside development; uploads are checked by their real content; libraries are watched by Dependabot.

## Look and feel (DailyGo brand)
The shop follows the DailyGo Cambodia brand sheet. **Only the look changed**: no feature, page flow, database or setting changed.
* **Colours:** green `#237A55` (main), gold `#F4B942` (accent: "Add to cart" and highlights), dark green `#253D30` (top bar), light `#F2F6EF` (page). They are set once at the end of `wwwroot/css/site.css` (the *DailyGo brand look* block), as Bootstrap colour variables, so a different brand only needs those lines changed.
* **Fonts:** Poppins (English) and Kantumruy Pro (Khmer), loaded from Google Fonts like the other fonts already were; Chinese keeps Noto Sans SC.
* **Home page:** when the admin has not put up banner pictures, the banner is the green brand banner with the tagline "Everything You Need, Every Day." (and the Khmer line), the ribbon "Shop Smart, Live Better", then a strip *Quality Products / Best Price / Fast Delivery / Friendly Support*, and the category tiles with round green icons. Banners made in *Admin > Banners* still replace the green banner.
* **Logo:** `wwwroot/img/logo-mark.svg` (a bag with a house, drawn for this shop; replace the file with the official logo when you have it) is shown in the top bar next to the shop name. The shop name is still the `Store:StoreName` setting; set it to `DailyGo Cambodia` to show the brand name (also used in e-mails and invoices). The app icons (`icon-192/512`, maskable, Apple, `favicon.ico`), the browser colour (`theme-color`), the installed-app colours and the e-mail header/button colours use the same brand.
* The Khmer wording of the tagline is the brand's own; the other new Khmer and Chinese lines are mine and should be read by a native speaker.
* **Desktop shortcut and app icons:** when someone installs the shop as an app (Chrome / Edge "Install"), the desktop shortcut, taskbar and start menu use the manifest icons. They are **transparent** with the logo filling the picture, in 48, 96, 192, 256 and 512 pixels (`wwwroot/img/icon-*.png`); `icon-maskable-512.png` keeps a solid background on purpose (phones cut it into a circle). The name under the icon is `Store:StoreName`; the short name (phones) is the whole words that fit in 12 letters ("DailyGo Cambodia" becomes "DailyGo"). To change the artwork, replace `logo-mark.svg` and regenerate the PNGs. A shortcut that is already installed keeps its old icon: uninstall the app and install it again (Windows may also keep the old icon in its icon cache for a while).

## VAT (basic version)
*Admin > Settings > VAT, Admin > VAT report, Seller Center > VAT.* A first version: it works out and reports the VAT **inside** the prices; it does not change what buyers pay. It is **not** an official tax-invoice system (see the end).
* **How it works:** prices already include VAT. The admin switches VAT on and sets the **rate** (start with 10, Cambodia's standard rate: please confirm with your accountant) and whether **delivery fees** are taxed. Each store says on its own *VAT* page whether it is **VAT-registered** and gives its VAT number (the marketplace does not check the number). Only registered stores have VAT worked out.
* **The VAT of a sale** is `price x rate / (100 + rate)` on what the store sells for: the price minus the **store's own** discounts (its coupons and discounts), plus its delivery share if delivery is taxed. Marketplace coupons and loyalty points do **not** lower it (the marketplace pays that part; it is the same base as commission). Example at 10%: a $12.00 item has $1.09 of VAT.
* **Frozen per order line:** the rate (and the delivery choice) is copied onto each order line when the order is placed, so changing the rate later never changes old orders. A seller discount given later recalculates that line.
* **Cancellations and returns:** a cancelled item no longer counts. A refunded return takes its **share of the VAT back** (kept on the return and on the line), so the report is lowered by it.
* **Where it shows:** "Prices include VAT" on the order page and in order e-mails; on the **invoice** "Includes VAT 10% · Store (VAT no. ...)" per store and the store's VAT number in a store's own invoice. The marketplace's own number is the existing invoice Tax ID setting (`Store:InvoiceTaxId`).
* **VAT report (admin)** and **your VAT report (each store):** a month at a time, per VAT-registered store: items, sales including VAT, VAT collected, VAT returned, **VAT to pay**, counted by the day the items were **delivered**. CSV export (spreadsheet-safe).
* **Account deletion** erases a closed store's VAT number; VAT already worked out stays on old orders.
* **Not included (ask your accountant what you need):** official **tax invoices** with a numbered sequence and the legal layout the General Department of Taxation accepts (the invoice here is an ordinary invoice with VAT lines); **VAT on the marketplace's own commission** and a VAT line on seller payout statements; the marketplace acting as the seller of record; several rates or **exempt / zero-rated products**; prices shown **without** VAT and VAT added at checkout; VAT on gift card sales and charity; filing in the GDT's format; checking VAT numbers. The report is a guide for the stores' own returns, not a tax filing.
