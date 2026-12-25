# Deploying OnlineStore to Windows Server (IIS)

This guide puts OnlineStore on **Windows Server 2019, 2022 or 2025** with **IIS** and **SQL Server**. With the included installer script it takes about 20 minutes.

**You need:**

- Administrator access to the server (Remote Desktop)
- SQL Server 2019 or later. The free Express edition is fine. It can be on the same server or another one.
- Optional: a domain name (for example `shop.yourcompany.com`) pointing at the server's public IP, for HTTPS.

**The package (`OnlineStore-Windows-Server.zip`):**

| File | What it is |
|---|---|
| `app\` | The compiled website (Release build) |
| `Install-OnlineStore.ps1` | Installs or updates the site in IIS |
| `create-database.sql` | Creates the database and login in SQL Server |
| `appsettings.Production.example.json` | Example of the settings file the installer creates |
| `DEPLOY-WINDOWS.md` | This guide |

---

## Step 1: Install the .NET 10 Hosting Bundle

1. On the server, open https://dotnet.microsoft.com/download/dotnet/10.0.
2. Under **ASP.NET Core Runtime**, download **Hosting Bundle** for Windows, then install it.
3. Open **Command Prompt as Administrator** and restart IIS:
   ```
   net stop was /y
   net start w3svc
   ```

If IIS is not installed yet, that's fine: the installer in step 4 installs it. In that case, run the Hosting Bundle installer **again after step 4** (choose *Repair*) so it can register with IIS.

## Step 2: Create the database

1. Open **SQL Server Management Studio (SSMS)** and connect as an administrator.
2. Open `create-database.sql` and **change the password** in Option A.
3. Run the script (F5). It creates the `OnlineStoreDB` database and an `onlinestore` login.

Your connection string is then:

```
Server=localhost;Database=OnlineStoreDB;User Id=onlinestore;Password=YOUR_PASSWORD;TrustServerCertificate=True;MultipleActiveResultSets=true
```

| SQL Server setup | Use as `Server=` |
|---|---|
| Default instance on the same server | `localhost` |
| SQL Server Express on the same server | `localhost\SQLEXPRESS` |
| Another server | `sqlserver01` or `10.0.0.5,1433` |

The website creates and upgrades its tables by itself on start-up. That is why the login needs `db_owner` on this one database.

## Step 3: Copy the package to the server

1. Copy `OnlineStore-Windows-Server.zip` to the server. You can copy and paste it over Remote Desktop, or use a network share.
2. Right-click the zip, choose **Properties**, tick **Unblock**, then click OK.
3. Extract it, for example to `C:\Deploy\OnlineStore-Windows-Server`.

## Step 4: Run the installer

Open **PowerShell as Administrator**:

```powershell
cd C:\Deploy\OnlineStore-Windows-Server
Set-ExecutionPolicy -Scope Process Bypass -Force
.\Install-OnlineStore.ps1 -ConnectionString "Server=localhost;Database=OnlineStoreDB;User Id=onlinestore;Password=YOUR_PASSWORD;TrustServerCertificate=True;MultipleActiveResultSets=true" -HostName "shop.yourcompany.com" -AdminEmail "admin@yourcompany.com"
```

- **No domain yet?** Leave out `-HostName`. The site then answers on any address on port 80.
- **Port 80 already used by "Default Web Site"?** Add `-StopDefaultWebSite`, or use another port with `-Port 8080`.
- **Want the demo shops and products?** Add `-WithSampleData`. It is meant for a test server, not for the live shop.

What the installer does:

1. Installs IIS if needed, and checks that the Hosting Bundle is installed.
2. Copies the site to `C:\inetpub\OnlineStore`.
3. Creates `appsettings.Production.json` with your connection string and a **random admin password**.
4. Creates an app pool `OnlineStore` (No Managed Code, ApplicationPoolIdentity).
5. Gives the site write access only to `wwwroot\uploads`, `App_Data\keys`, `App_Data\driver-documents`, `App_Data\voice`, `App_Data\returns` and `logs`.
6. Creates the IIS website and opens the firewall for ports 80 and 443.
7. Opens the home page to check that it works.

At the end it prints the **admin email and password**. Save them.

Then open `http://shop.yourcompany.com` (or `http://SERVER-IP`) and sign in as the admin. The first time, the site asks you to set up **two-step login**: have an authenticator app on your phone (Google Authenticator or Microsoft Authenticator) and keep the recovery codes it shows. See *Logging in* in Step 7.

## Step 5: Turn on HTTPS (free certificate)

1. In your DNS provider, create an **A record** that points `shop.yourcompany.com` to the server's public IP.
2. Download **win-acme** from https://www.win-acme.com and extract it to `C:\win-acme`.
3. Run `wacs.exe` as Administrator.
4. Choose **N** (create a certificate), select the **OnlineStore** site, and accept the defaults.

win-acme gets a free Let's Encrypt certificate, adds the HTTPS binding on port 443, and renews it automatically. The site already redirects HTTP to HTTPS once a certificate exists.

If you already have a certificate (a `.pfx` file), import it instead: open **IIS Manager**, go to **Server Certificates**, then **Import**. Then open **OnlineStore**, choose **Bindings**, click **Add**, and pick **https** with your certificate.

## Step 6: Set your shop details

Edit `C:\inetpub\OnlineStore\appsettings.Production.json` (open Notepad as Administrator):

- `Store` section: your **bank account** (buyers see it at checkout).
- **Delivery fees** are set per province in the site: marketplace defaults under **Admin → Delivery fees**, and each seller's own under **Seller Center → Delivery fees**. On first start the defaults are Phnom Penh $1.50 (`Store:DeliveryFee`), other provinces $3.00, free over $30 (`Store:FreeDeliveryThreshold`). After that, change them in the form. Sellers receive their own delivery fees in their payouts.
- **Delivery companies** (Admin → Delivery companies): check the list and add each company's phone and tracking page (`https://…{0}`, where `{0}` is the tracking number). Sellers pick one when they ship.
- `Store:MaxSellerDiscountPercent` (100): the largest discount a seller can give by hand on their items in one order.
- `Store:DriverCashLimit` (100): how much cash-on-delivery money (in $) a driver may hold before they must hand it in to take new jobs.
- `Store:DriverOfferMinutes` (10): how long a seller's favourite driver has the job alone before other drivers see it.
- `Store:ReturnDays` (7): how many days after delivery a buyer can ask to return an item. **Keep it at or below `Store:PayoutHoldDays`** (7), because an item that was already paid out to the seller can no longer be returned through the site.
- `Store:ReturnAnswerDays` (3): how long a store has to answer a return before the buyer can ask you to decide.
- `Store:InvoiceCompanyName`, `InvoiceAddress`, `InvoicePhone`, `InvoiceEmail`, `InvoiceTaxId` (your VATTIN), `InvoiceFooter`: printed on every invoice and receipt. Leave a value empty to hide that line.
- `ConnectionStrings`: only if the database moves.

After saving, restart the site:

```powershell
Restart-WebAppPool OnlineStore
```

Then sign in as admin and:

- Approve sellers under **Admin → Sellers**.
- Add or rename categories under **Admin → Categories**.
- Check the marketplace commission (`Store:CommissionPercent`, 10% by default). You can change it for a single seller under **Admin → Sellers → View**.

## Step 7: Online payments, e-mails and payouts

All of these are in `appsettings.Production.json`. Run `Restart-WebAppPool OnlineStore` after each change.

### Site address

Set `Store:PublicBaseUrl` to your HTTPS address, for example `https://shop.example.com`. E-mail links use it, and so does the address payment gateways call back (the webhook). That address must be reachable from the internet over HTTPS.

Share previews on Facebook and Telegram (picture, name and price) also use this address. To use your own logo on the preview card, replace `app\wwwroot\img\share.png` with a 1200 × 630 picture.

The **Use my location** button at checkout only works over HTTPS. Map pictures come from OpenStreetMap by default (`Store:MapTileUrl`); for a busy shop, sign up with a map-tile provider and put its address there.

### Card and KHQR

`Payments:Card` and `Payments:Khqr` choose the gateway for each method. An empty value switches that method off. Cash on delivery and bank transfer always work.

| Value | What it is | You need |
|---|---|---|
| `PayWay` | **ABA PayWay** hosted checkout: Visa, Mastercard, UnionPay, JCB and ABA KHQR | A PayWay merchant account. Put the `MerchantId` and `ApiKey` (the "public key" from the PayWay portal) under `Payments:PayWay`. Start with `BaseUrl` = `https://checkout-sandbox.payway.com.kh`, and switch to `https://checkout.payway.com.kh` when PayWay approves you for live payments. |
| `Bakong` | **Bakong KHQR** from the National Bank of Cambodia. Any Bakong-member bank app can pay it (ABA, ACLEDA, Wing, Canadia…). KHQR only. | A Bakong account (`AccountId`, e.g. `yourshop@aclb`) and an API token from https://api-bakong.nbc.gov.kh. The token expires, so renew it in time. The Bakong API may only answer servers in Cambodia. |
| `Simulator` | Test page that approves or declines a payment without money | Development only. It is refused on a live server unless `AllowSimulatorOutsideDevelopment` is `true`. Never turn it on for real customers. |

Examples:

- Cards and KHQR both through ABA: `"Card": "PayWay", "Khqr": "PayWay"`
- Cards through ABA, KHQR through Bakong: `"Card": "PayWay", "Khqr": "Bakong"`

How it works and why it is safe:

1. After checkout, the buyer has `PaymentTimeoutMinutes` (30) to pay. The items are reserved during that time. If the order is not paid in time, it is cancelled automatically and the stock is released.
2. PayWay calls `https://<your site>/payments/webhook/payway` when a payment finishes. The site **never trusts that message by itself**. It asks PayWay's Check Transaction API for the real status and amount before it marks the order as paid.
3. Bakong sends no webhook. The pay page and a background job (every minute) ask the Bakong API whether the KHQR was paid.
4. Card numbers never reach this site. Buyers type them on PayWay's page.
5. A payment that arrives after an order was cancelled is recorded as **Refund due**. So is money for items a seller couldn't supply. Admins see these on the dashboard.
6. **Refunds.** Card and KHQR refunds are sent back through the gateway by themselves when the gateway can refund (the simulator, and PayWay once `Payments:PayWay:RefundsEnabled` is `true` with the `RsaPublicKey` from PayWay). Bakong KHQR, cash on delivery and bank transfers can't be refunded by the site: send the money from your bank, then click **Mark refund sent** on the order. A refund that fails is not tried again by itself: check the gateway's portal, then click **Send refund … through …** again or send it by hand. See *Automatic refunds* in the README.

Before going live, ask PayWay to confirm that the purchase fields and hash in `Services/Payments/Gateways.cs` match your merchant account's API version. Then make a test payment in the sandbox.

### E-mail notifications

Fill in the `Email` section with an SMTP mailbox, for example Microsoft 365: `Host` = `smtp.office365.com`, `Port` = 587, `EnableSsl` = true, plus `UserName`, `Password` and `From`. With no `Host`, e-mails are only written to the log. Each e-mail is in the language the user last chose on the site.

**E-mail is also needed for "Forgot your password?" and for confirming new accounts**: both links are sent by e-mail only. Without SMTP, users who forget their password need an admin to help, and new accounts are not asked to confirm their address (see *Logging in* below).

Buyers are e-mailed when an order is received, paid, shipped, delivered or cancelled. Sellers are e-mailed about new orders (card/KHQR orders only once paid), cancellations, new reviews, store approval and payouts.

### Seller payouts

The marketplace collects all payments and pays sellers their earnings: the item price, minus the commission, minus the seller's own coupons. A sale can be paid out `PayoutHoldDays` (7) days after delivery, once the buyer has paid. Sellers save their bank account and request a payout (at least `MinimumPayout`) under **Seller Center → Earnings & payouts**. You transfer the money from your bank, then record the reference under **Admin → Seller payouts → Mark as paid**.

---

### Telegram notifications

Users can get the same notifications in Telegram as well as by e-mail (My Profile → **Connect Telegram**). To turn it on:

1. In Telegram, open **@BotFather**, send `/newbot`, and choose a name and a username ending in `bot`, for example `MyShopKhBot`.
2. BotFather replies with a **token** like `123456789:AAH...`. Keep it secret.
3. In `appsettings.Production.json`, fill in the `Telegram` section:
   * `BotToken`: the token.
   * `BotUsername`: the username without `@`, for example `MyShopKhBot`.
4. Restart the site: `Restart-WebAppPool OnlineStore`.

The server asks Telegram for new messages by itself (`UseWebhook` = false). This works behind any firewall and needs outgoing HTTPS to `api.telegram.org` only.

If you prefer Telegram to call your site instead, set `UseWebhook` = true and `Store:PublicBaseUrl` to your `https://` address. The installer already put a random `WebhookSecret` in the settings.

Buttons in Telegram messages need a public `https://` address in `Store:PublicBaseUrl`; without one, the link is written out as text. Password-reset links are never sent to Telegram.

### Voice messages in chat

Buyers and sellers can record voice messages (up to 2 minutes) in the chat. Browsers allow the microphone only on **HTTPS** pages (Step 5), so turn HTTPS on first. The recordings are stored in `App_Data\voice`, and only the two people in the chat and admins can play them.

### Logging in: e-mail confirmation, two-step login, Google and Facebook

These settings are in the `Account` section.

**E-mail confirmation** (`RequireConfirmedEmail`, on by default). A new account has to click the link in a "Confirm your e-mail address" message before it can log in. The link works for 3 days, and the log-in page offers to send it again.
* This only applies once the `Email` section is filled in. Without SMTP nobody could confirm, so accounts are accepted straight away.
* Accounts that existed before this version, and accounts made with Google or Facebook, count as confirmed.
* If someone never gets the e-mail, open them in **Admin → Buyers / Sellers** and click **Mark as confirmed**.

**Two-step login** (`RequireTwoFactorFor`, default `"Admin,Seller"`). Admins and sellers must turn it on before their dashboard opens. The first time they log in, the site shows a QR code to scan with an authenticator app (Google Authenticator, Microsoft Authenticator …). After that, every log-in asks for the 6-digit code from the app.
* **Before your first log-in as admin, install an authenticator app on your phone.**
* After set-up, the site shows 10 **recovery codes**. Each one logs in once if the phone is lost, so keep them somewhere safe.
* "Don't ask again on this device" skips the code on that browser for a while.
* Everybody else (buyers, drivers) can turn it on in **My Profile** if they want. Set `"Admin,Seller,Driver"` to require it for drivers too, or `""` to make it optional for everybody.
* **Lost phone and no recovery codes:** another admin opens the person in **Admin → Buyers / Sellers** and clicks **Turn off** next to *Two-step login*. Check who they are first. They set it up again at their next log-in.
* The phone's clock must be right (automatic time), otherwise the codes are refused.

**Log in with Google**
1. Go to <https://console.cloud.google.com/> and create a project. Under **APIs & Services → OAuth consent screen**, choose *External* and fill in the shop name and your e-mail.
2. **Credentials → Create credentials → OAuth client ID**, type *Web application*.
3. Under *Authorized redirect URIs*, add `https://shop.example.com/signin-google` (your address).
4. Copy the **Client ID** and **Client secret** into `Account:Google:ClientId` and `Account:Google:ClientSecret`.

**Log in with Facebook**
1. Go to <https://developers.facebook.com/apps/>, create an app of type *Consumer* (or "Authenticate and request data from users with Facebook Login"), and add **Facebook Login**.
2. Under *Facebook Login → Settings → Valid OAuth Redirect URIs*, add `https://shop.example.com/signin-facebook`.
3. Copy the **App ID** into `Account:Facebook:ClientId` and the **App Secret** into `Account:Facebook:ClientSecret`. Switch the app to **Live** mode.

Google and Facebook both require HTTPS (Step 5). The "Continue with Google / Facebook" buttons only appear for the ones you have filled in.
* The first time someone uses one, they check their name, phone and province, and choose whether they want to buy or to sell.
* If an account with that e-mail already exists, it is **not** joined automatically. The person logs in with their password once and clicks **Connect** in **My Profile**.
* Drivers register with the normal form, because the form asks for an ID photo.

### Phone log-in by SMS (Twilio)

Buyers can sign up and log in with their phone number and a code by SMS. Until an SMS provider is set, the phone buttons are hidden.

1. Make an account at <https://www.twilio.com>, add money (each SMS to Cambodia costs a few US cents), and open **Console → Account info**.
2. Copy the **Account SID** into `Sms:Twilio:AccountSid` and the **Auth Token** into `Sms:Twilio:AuthToken`.
3. Sender: in **Messaging → Senders**, buy a number and put it in `Sms:Twilio:From` (`+1…`), or register a sender name (for example `OnlineStore`, needs Twilio's approval for Cambodia). With a Messaging Service, put its `MG…` id in `MessagingServiceSid` instead.
4. In **Messaging → Settings → Geo permissions**, tick **Cambodia**.
5. Keep `"Provider": "Twilio"`, restart the site, and try **Log in → Log in with a code by SMS** with your own phone.

To save money: lower `CodesPerNumberPerDay`, or set `OrderUpdates` to `false` so accounts without e-mail get no order SMS.

### Request limits and captcha

**Request limits** (`RateLimits`) are on by default: too many log-in tries, sign-ups, password e-mails, coupon codes or form posts from one visitor get a "Please wait" page. Change the numbers in `appsettings.Production.json` if real customers hit them (many phones on one mobile network can share an address). The limits use the visitor's IP address as IIS sees it; if the site is behind Cloudflare or another proxy, set up forwarded headers first, or everyone looks like the proxy.

**Captcha** (Cloudflare Turnstile, free):
1. Go to <https://dash.cloudflare.com> → **Turnstile** → **Add widget**. Add your site's address (for example `shop.example.com`) and choose *Managed*.
2. Copy the **Site key** into `Captcha:SiteKey` and the **Secret key** into `Captcha:SecretKey`, then restart the site.
3. Sign-up and "Forgot password" now show the captcha, and the log-in form shows it after `LoginFailuresBeforeCaptcha` (3) wrong passwords from one address (`0` = always).

If Cloudflare can't be reached, or the secret key is wrong, forms are let through (the request limits still apply) and the log says so.

### Delivery drivers

Drivers register on the site and wait for approval. In **Admin → Drivers**, open each new driver, check the ID photo, and click **Approve**.
When a driver brings in the cash they collected, open the driver and click **Mark cash received**.
Driver payouts appear in **Admin → Payouts** next to seller payouts.

### Returns, invoices and exports

- **Returns:** disputed returns appear on the admin dashboard and under **Admin → Returns**. After a refund is approved, the amount shows as **Refund due** on the order: send the money to the buyer, then click **Mark refund sent** on the order page. Return photos are kept in `App_Data\returns`.
- **Invoices:** buyers, sellers and admins open them from the order page and use **Print / Save as PDF** (the browser's print window, choose *Save as PDF*). Fill in the `Store:Invoice…` settings first (Step 6).
- **Exports for accounting:** **Admin → Orders → Export orders / Sales by store**, **Admin → Payouts → Export**, **Admin → Returns → Export** (Excel or CSV). Sellers have **Export my sales** and **Export payouts**.

### Marketplace settings, guide videos and support chat

- **Admin → Settings:** photos per product (1–8) and which roles must watch their guide video. Sellers and drivers must watch theirs before working. **After updating from an older version, existing sellers and drivers are asked to watch their guide once.** Turn the requirement off there if you don't want that.
- **Replacing a guide video:** upload an MP4 (up to 100 MB) per role and language on the same page. Files are saved in `wwwroot\uploads\guides`. The installer gives the site write access to that folder, and the included `web.config` allows uploads of that size in IIS. Updates keep them.
- **Payment methods per store:** **Admin → Sellers → open the store → Store rules**. Sellers can switch methods off under **Seller Center → Payment methods**.
- **Support chat:** **Admin → Support chat**. It needs nothing extra (same WebSocket connection as below).

### Live dashboards and chat

The admin and seller dashboards update by themselves, and buyers and sellers can chat in real time. Both use **WebSockets**, which the installer turns on in IIS (the *WebSocket Protocol* feature). Nothing else needs setting up.

- **One server:** works as installed.
- **Several web servers behind a load balancer:** SignalR then needs a shared backplane, such as Azure SignalR Service or Redis. Ask for that change if you scale out.
- **Firewall or proxy in front of IIS** (Cloudflare, a reverse proxy): it must allow WebSocket connections to `/hubs/live`. If it doesn't, the site falls back to slower long polling, which still works.

---

## Updating to a new version

1. Build a new package. On your PC, in the project folder:
   ```
   dotnet publish -c Release -o publish
   ```
   Then replace the `app\` folder in the package with the new `publish` folder. Or ask Claude for a new package.
2. Copy it to the server and extract it.
3. Run the installer **without parameters**:
   ```powershell
   .\Install-OnlineStore.ps1
   ```

During the copy, visitors see a short "Updating" page. Your settings, uploaded product photos, login keys and the database are kept. Database changes in a new version are applied automatically on start-up.

After updating to the version with the activity log, flash sales and loyalty points, nothing has to be set up: loyalty points are **on** with the defaults (1 point per $1, 100 points = $1 off). Check them under **Admin → Settings → Loyalty points and invite rewards**, or switch them off there. Points for orders delivered before the update are given within a minute of the first start. Banner pictures are stored with the product photos in `wwwroot\uploads`, so keep that folder in your backups.

After updating to the version with **store games**, nothing has to be set up. New games from stores wait under **Admin → Store games** until someone with the Catalogue role approves them. Entries, spins and lucky draws are handled by the site every minute, by the site itself. The installer sets the app pool to "Always running"; if your server lets the site go to sleep, winners are picked as soon as it wakes up again.

After updating to the version with **product approval, questions and cart reminders**, two things are **on** straight away: new products from stores wait under **Admin → Products to approve** before buyers can see them (products already on sale are not affected), and buyers who leave items in their cart get one reminder e-mail after 24 hours. You can switch either off, or change the hours, under **Admin → Settings → New products and cart reminders**. Cart reminders need working e-mail (see the e-mail settings above).

After updating to the version with **Riel prices, recently viewed and store holiday**, Riel prices are **on** with a rate of 4,100 Riel for $1. Check the rate under **Admin → Settings → Prices in Riel** and update it there when the market rate changes (or switch Riel off). Store holidays use the server's date, so make sure the server's time zone is Cambodia (UTC+7, "SE Asia Standard Time"): a store then closes and opens again at local midnight.

After updating to the version with **follow a store, price-drop e-mails and Buy again**, nothing has to be set up. The "News from {store}" and "Price dropped" e-mails are checked every 15 minutes by the site itself and need working e-mail. Set `Store:PublicBaseUrl` (Step 7) so these e-mails have a button back to the shop.

## Backups

A backup you have never restored is a hope, not a backup. This version makes backups automatic, checks them, and shows you if they stop.

### What is backed up

Each night one **set** is made (a folder named like `2026-12-22_023000`) with:

| File | What is in it |
|---|---|
| `database.bak` | The whole SQL Server database (orders, accounts, products, payouts ...), compressed when your SQL Server edition allows it, and checked with `RESTORE VERIFYONLY` |
| `files.zip` | `App_Data` (**the encryption keys**, chat voice messages, return photos, drivers' ID photos), `wwwroot\uploads` (product photos) and `appsettings.Production.json` |
| `manifest.json` | Sizes and SHA-256 checksums. It is written last: a set without it is a failed run and is cleaned up |

Without `App_Data\keys` a restored site logs everyone out and cannot read some saved tokens, so the keys are part of the backup. Sets older than 14 days are removed (the newest 3 are always kept).

### Set it up (once, about 10 minutes)

1. **Choose where backups go.** A **different disk** from the site (for example `D:\Backup\OnlineStore`), and a **second place** away from this computer (`-OffsiteFolder`): a network share (`\\nas\backups\onlinestore`), an external disk that you swap, or a folder that a sync program uploads to the cloud (OneDrive, Google Drive for desktop, Dropbox ...). If the server is stolen, burns or is hit by ransomware, backups on the same computer go with it.
2. Open **Windows PowerShell as Administrator**, go to the `deploy\backup` folder of the downloaded site and run:

```powershell
.\Register-BackupTask.ps1 -BackupPath D:\Backup\OnlineStore -OffsiteFolder \\nas\backups\onlinestore
```

It copies the scripts to `C:\ProgramData\OnlineStore\Backup` (the task runs as SYSTEM, so that folder is limited to Administrators and SYSTEM), limits the backup folder to Administrators and SYSTEM too, creates a task **OnlineStore Backup** for **02:30 every night** (change it with `-At 03:15`), runs it once and tells you whether it worked. Run it again after updating the site to refresh the copies.

3. **If it says "permission denied"**, the account that runs the task (SYSTEM) may not back up the database yet. In SSMS, as an administrator, run (replace `OnlineStoreDB` if your database has another name):

```sql
CREATE LOGIN [NT AUTHORITY\SYSTEM] FROM WINDOWS;
USE [OnlineStoreDB];
CREATE USER [NT AUTHORITY\SYSTEM] FOR LOGIN [NT AUTHORITY\SYSTEM];
ALTER ROLE db_backupoperator ADD MEMBER [NT AUTHORITY\SYSTEM];
```

   Do **not** give this right to the web site's own login (`onlinestore`): the site does not need it. Then run `Register-BackupTask.ps1` again.
4. **Check it.** Open **Admin dashboard**: a green line *Backups: the last good one is N hour(s) old* appears (only full admins see it), and `https://your-site/health` shows `"backup":"Healthy"`. If a backup is late or failing the dashboard turns yellow or red, `/health` shows *Degraded* or *Unhealthy*, and the admins get an e-mail (at most once a day). Thresholds are in the `Backup` section of `appsettings.Production.json` (`MaxAgeHours` 36, `CriticalAgeHours` 72).

To back up by hand at any time: `.\Backup-OnlineStore.ps1 -BackupPath D:\Backup\OnlineStore`. The story of every run is in `backup.log` in the backup folder.

### Restore (practice it once on a test server!)

1. On the server (an Administrator PowerShell), pick a set and run:

```powershell
C:\ProgramData\OnlineStore\Backup\Restore-OnlineStore.ps1 -BackupSet D:\Backup\OnlineStore\2026-12-22_023000 -HealthUrl https://your-site/health
```

2. It checks the checksums (a damaged set is refused), asks you to type `RESTORE`, makes a **safety backup of the current state first**, stops the site, replaces the database and the files, starts the site and checks `/health`. Everything since that backup (orders, accounts, photos) is lost, so tell people first.
3. **New server:** first do the normal installation (steps 1 to 4 above): create the empty database and the login with `create-database.sql` **using the same login name and password as before**, then run `Install-OnlineStore.ps1`. Then run the restore command with `-IncludeSettings` (it puts back `appsettings.Production.json` with your passwords, and the encryption keys). The script also ties the site's database user to its login again, which is what breaks after a restore onto another server ("orphaned user"); if it cannot, it prints the one SQL line to run yourself.
4. Log in, open a few orders and a product photo, and check the dashboard.

### Good to know

* **Personal data:** backups hold everything, including drivers' ID photos and the settings file with passwords. Keep the backup and offsite folders private (the script restricts the local one), and use BitLocker or an encrypted drive for disks you carry away. The ZIP and the `.bak` are **not** encrypted.
* **Deleted accounts** (*My Profile > Your data*) are erased from the live database at once, but an older backup still has them until it is removed (14 days by default). If you restore, people who deleted their account would come back: delete them again (*Admin > person > Delete account*). Keep this in mind when you choose `-KeepDays`.
* **SQL Server on another computer:** run the backup script on the SQL Server computer (or use SQL Server Agent), because the database file is written there.
* **Compression:** if your SQL Server edition cannot compress backups, the script falls back to uncompressed files by itself.
* **Space:** plan for about 14 times the size of one set, plus the same again for the offsite place. `Admin dashboard` shows the sizes.
* **The scripts' own tests** (no SQL Server needed): `pwsh deploy\backup\Test-BackupLib.ps1` (also run on every push by GitHub).

| Message in `backup.log` | What to do |
|---|---|
| `Cannot open backup device ... Access is denied` or `permission was denied` | Step 3 above (SYSTEM needs `db_backupoperator`), or SQL Server's service account cannot write to the folder |
| `Cannot find ...appsettings.Production.json` | Wrong `-InstallPath` (default `C:\inetpub\OnlineStore`) |
| `... is not visible from this computer` | SQL Server is on another computer: run the script there |
| `Another backup is still running` | A run is in progress, or crashed: the lock is ignored after 6 hours |
| `The copy to ... failed` | The offsite place is not reachable. The local backup is fine; the dashboard says there is no copy outside this server |
| `The backups are on the same drive as the site` | Choose another disk with `-BackupPath` |

## Troubleshooting

| You see | Cause and fix |
|---|---|
| **HTTP Error 500.19** | The Hosting Bundle is missing or was installed before IIS. Install it (or Repair), then run `net stop was /y` and `net start w3svc`. |
| **HTTP Error 500.30 – app failed to start** | Usually the database connection. Look in **Event Viewer → Windows Logs → Application** (source *IIS AspNetCore Module V2*). For more detail, set `stdoutLogEnabled="true"` in `C:\inetpub\OnlineStore\web.config` and read the files in `C:\inetpub\OnlineStore\logs`. Turn it off again afterwards. |
| *Login failed for user 'onlinestore'* | Wrong password, or SQL Server only allows Windows logins. In SSMS, right-click the server, open **Properties → Security**, choose **SQL Server and Windows Authentication mode**, then restart SQL Server. |
| *A network-related error … server was not found* | Wrong `Server=` value. For Express use `localhost\SQLEXPRESS`, and enable TCP/IP in *SQL Server Configuration Manager*. |
| The site loads without styles or images | Run the installer again. If it still fails, check that `C:\inetpub\OnlineStore\wwwroot` exists. |
| Product photo upload fails | The app pool needs write access: `icacls C:\inetpub\OnlineStore\wwwroot\uploads /grant "IIS AppPool\OnlineStore:(OI)(CI)M"` |
| Everyone gets signed out after a restart | `App_Data\keys` is missing or not writable. Run the installer again. |
| The port is already in use | Another site uses port 80. Use `-StopDefaultWebSite` or `-Port 8080`. |
| Card/KHQR options don't appear at checkout | `Payments:Card` / `Payments:Khqr` are empty, the gateway's keys are missing, or you chose `Simulator` on a live server. |
| PayWay payments stay "waiting" | `Store:PublicBaseUrl` must be your public HTTPS address so PayWay can reach `/payments/webhook/payway`. The background check still confirms payments within a minute. |
| An automatic refund is **Failed** | Read the message next to it on the order page. "Unclear answer" or "cut off": look in the gateway's portal first; the money may have gone. Then click **Send refund … through …** again, or send it by hand and click **Mark refund sent**. |
| Customers see "Too many tries. Please wait" | Raise the numbers in the `RateLimits` section. Behind Cloudflare or another proxy, set up forwarded headers so each visitor has their own address. |
| No **Log in with a code by SMS** button | `Sms:Provider` is empty or the Twilio keys are missing. On a server, `Simulator` is ignored. |
| "We could not send the SMS" | Look for "Twilio" in the log. Common causes: no money on the account, Cambodia not ticked under *Geo permissions*, or a sender name that isn't approved. |
| The SMS arrives late or not at all | Check the message in **Twilio Console → Monitor → Messaging logs**. Some Cambodian networks block unknown sender names; try a number as the sender. |
| Sign-up says "Please confirm that you are not a robot" every time | The `Captcha:SiteKey` doesn't belong to your address: add the domain to the widget in Cloudflare Turnstile. |
| KHQR payments are never confirmed | The Bakong token expired or the server can't reach `api-bakong.nbc.gov.kh`. Look for "Bakong" in the log. |
| Dashboards don't update by themselves / chat messages only appear after a reload, and the pill says **○ Reconnecting…** | The WebSocket Protocol feature is missing in IIS. Run `Install-WindowsFeature Web-WebSockets` (Windows Server), or tick it under *Windows Features* on Windows 10/11, then `iisreset`. Also check that no proxy blocks `/hubs/live`. |
| New users can't log in: "Please confirm your e-mail address first" | The confirmation e-mail did not arrive (check spam, and the *No e-mails arrive* row). They can click **Send me the confirmation link again**, or an admin clicks **Mark as confirmed** on their page. |
| "That code is not right" at two-step login | The phone's clock is off: turn on automatic date and time. Or the code was typed for another account in the app. |
| The only admin lost their phone and recovery codes | In SSMS: `UPDATE AspNetUsers SET TwoFactorEnabled = 0 WHERE Email = 'admin@yourshop.com'` and `DELETE FROM AspNetUserTokens WHERE LoginProvider = '[AspNetUserStore]' AND UserId = (SELECT Id FROM AspNetUsers WHERE Email = 'admin@yourshop.com')`. Then log in and set it up again. |
| Google says *redirect_uri_mismatch* / Facebook says *URL blocked* | The redirect address at Google/Facebook must be exactly `https://<your address>/signin-google` or `/signin-facebook`, and the site must use HTTPS. |
| No e-mails arrive | Check the `Email` section. Microsoft 365 needs **Authenticated SMTP** turned on for the mailbox. Failures are written to the log. |
| Return photos don't upload ("Access denied" in the log) | The app pool needs write access to `App_Data\returns`. Run the installer again, or `icacls C:\inetpub\OnlineStore\App_Data\returns /grant "IIS AppPool\OnlineStore:(OI)(CI)M"`. |
| A buyer says there is no **Return / problem** button | The item must be delivered, within `Store:ReturnDays`, not already paid out to the seller, and without an open request. |
| Khmer in a CSV file looks like `áž€` in Excel | Open it by double-clicking (the file has a BOM). In older Excel use **Data → From Text/CSV** and choose *65001: Unicode (UTF-8)*. Or download **Excel (.xlsx)** instead. |
| Khmer text shows as boxes | Very old browsers only. The site loads the Noto Sans Khmer font from Google Fonts, so the server's visitors need internet access to `fonts.googleapis.com`. |

## Manual setup (without the script)

> **A live site needs its own administrator password.** Whatever way you install, `appsettings.Production.json` must have `"Seed": { "AdminPassword": "<your own strong password>", "SampleData": false }` (the installer does this for you with a random password). Without it, the site **refuses to start** (error "Seed:AdminPassword is missing") instead of creating an administrator with a password everybody knows. The development passwords (`Admin@12345` and so on) and the placeholders in the example file are refused. See `docs/SECURITY-REVIEW.md`.

1. Install the Hosting Bundle (step 1) and create the database (step 2).
2. Copy the contents of `app\` to `C:\inetpub\OnlineStore`.
3. Copy `appsettings.Production.example.json` to `C:\inetpub\OnlineStore\appsettings.Production.json` and fill it in.
4. In **IIS Manager**, go to **Application Pools → Add**. Name it `OnlineStore` and set .NET CLR version to **No Managed Code**.
5. Go to **Sites → Add Website**. Name it `OnlineStore`, choose the `OnlineStore` pool, use path `C:\inetpub\OnlineStore`, and set your host name and port.
6. Give `IIS AppPool\OnlineStore` the **Modify** permission on `wwwroot\uploads`, `App_Data` and `logs`. Create those folders if they don't exist.
7. Browse to the site. The first start creates the tables and the admin account from the `Seed` settings.

You can also deploy from Visual Studio: right-click the project, choose **Publish**, then **Web Server (IIS)**, then **Web Deploy**. Steps 1, 2 and 6 are still needed.

### Monitoring: know when the shop is down

1. **Uptime check.** Open `https://shop.example.com/health` in a browser: it should show `"status":"Healthy"`. Then add that address to a free uptime service (UptimeRobot, Better Stack …) with a 1 to 5 minute check, and set it to e-mail or message you when it is down. The page returns **503** when the database is unreachable or the disk is almost full.
2. **Error alerts.** Fill in the `Email` section (see *E-mail*) and, if you like, `Monitoring:AlertEmails` in `appsettings.Production.json`. Admins who linked Telegram get the alert there too. Restart the site after changing the file: `Restart-WebAppPool OnlineStore`.
3. **Where the details are.** The alert only names the kind of error and the page. For the full error, turn on `stdoutLogEnabled="true"` in `web.config` and read the newest file in `C:\inetpub\OnlineStore\logs`, or open **Event Viewer → Windows Logs → Application**. Turn the log off again when you are done (the folder grows).
4. **Test it once.** Stop the SQL Server service for a minute: the uptime check should turn red and `/health` should show `"database":"Unhealthy"`. Start SQL Server again.

### Behind Cloudflare (or another proxy)

> **Using a tunnel program (`cloudflared`) on the same server or PC?** Then the connection comes from the machine itself, not from Cloudflare's addresses, so do **not** use the preset below. Use `"Proxy": { "Enabled": true, "Preset": "", "ForwardedForHeader": "CF-Connecting-IP" }` instead (the framework then trusts the machine itself). Tested: with the preset the tunnel's HTTPS header is ignored and the log-in cookie is not marked secure. See `TEST-ON-MY-PC.md`.

If your domain goes through Cloudflare (orange cloud), the server sees Cloudflare's addresses and not your visitors'. Add this to `appsettings.Production.json` (see `Proxy` in the example file) and restart with `Restart-WebAppPool OnlineStore`:

```json
"Proxy": { "Enabled": true, "Preset": "Cloudflare" }
```

* Without it, 20 log-in tries per 5 minutes would be shared by **everyone** using Cloudflare's nearest server, and real customers would see "Please wait".
* In Cloudflare set **SSL/TLS mode** to *Full (strict)* (with a certificate on IIS, see Step 5), otherwise visitors can get redirect loops.
* Optional: in IIS or the Windows firewall, allow ports 80 and 443 only from Cloudflare's addresses (https://www.cloudflare.com/ips/), so nobody can bypass it.
