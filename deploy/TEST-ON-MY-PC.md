# Test the shop on my own Windows PC (free)

This puts OnlineStore on **your own Windows 10 or 11 PC** with IIS and SQL Server Express (both free), and gives it a **public HTTPS address with a free Cloudflare tunnel**. You can open it on your phone, send the link to friends, install it as an app and try push notifications. Nothing needs a router setting or a paid server. It takes about **45 minutes** the first time.

> **This is for testing, not for real customers.** The address works only while your PC is on, awake, and the tunnel window is open. The address changes each time you start the tunnel (see "Later" at the end for a fixed one).

> **Easier way:** download **OnlineStore-Setup** from GitHub (Actions > Build the Windows package > Artifacts) and double-click `OnlineStore-Setup.exe`. It does Parts 2a, 2b, 3 and 4 below for you. See `SETUP-EXE-GUIDE.md`. The steps below are the manual way and still work.

**You need:** a Windows 10/11 PC where you are an administrator, about 5 GB of free disk space, and internet.

---

## Part 1: Get the package

The package is built by GitHub, so you do not need any developer tools.

1. Open your repository on GitHub, then **Actions**, then **Build the Windows package**.
2. Open the newest green run. At the bottom, under **Artifacts**, download **OnlineStore-Windows-Server**.
3. Extract the downloaded zip, for example to `C:\Deploy\OnlineStore-Windows-Server`. You should see `app`, `Install-OnlineStore.ps1`, `create-database.sql` and this guide.
4. Right-click the zip file **before extracting**, choose **Properties**, tick **Unblock** if it is there, and click OK.

## Part 2: Install the free programs (once)

**2a. Turn on IIS.** Open **PowerShell as Administrator** and paste (one line):

```powershell
Enable-WindowsOptionalFeature -Online -All -NoRestart -FeatureName IIS-WebServerRole,IIS-WebServer,IIS-CommonHttpFeatures,IIS-DefaultDocument,IIS-StaticContent,IIS-HttpErrors,IIS-HttpLogging,IIS-RequestFiltering,IIS-ApplicationDevelopment,IIS-WebSockets,IIS-ManagementConsole,IIS-ManagementScriptingTools
```

Restart the PC if it asks. (WebSockets is what makes live dashboards and chat work. Scripting Tools is what the installer uses.)

**2b. .NET 10 Hosting Bundle.** Go to https://dotnet.microsoft.com/download/dotnet/10.0, under **ASP.NET Core Runtime** download **Hosting Bundle**, and install it. Then, in PowerShell as Administrator:

```powershell
net stop was /y
net start w3svc
```

**2c. SQL Server Express (the database).**
1. Download **SQL Server 2022 Express** from https://www.microsoft.com/sql-server/sql-server-downloads and choose the **Basic** installation.
2. Install **SQL Server Management Studio (SSMS)**, also free, from the link on the Express installer's last page.
3. In SSMS connect to `localhost\SQLEXPRESS`. Right-click the server, choose **Properties, Security**, select **SQL Server and Windows authentication mode**, click OK. Then right-click the server and choose **Restart**.

(Basic installs allow only Windows logins. The site's database login is a SQL login, so this switch is needed.)

**2d. The tunnel program.** In PowerShell:

```powershell
winget install --id Cloudflare.cloudflared
```

Close and reopen PowerShell afterwards. No Cloudflare account is needed for the quick tunnel.

## Part 3: Create the database

1. In SSMS open `create-database.sql` from the package.
2. **Change the password** in Option A to your own strong password (write it down).
3. Press **F5**. It makes the database `OnlineStoreDB` and the login `onlinestore`.

## Part 4: Install the site

In **PowerShell as Administrator**, in the package folder (change `YOUR_PASSWORD`):

```powershell
cd C:\Deploy\OnlineStore-Windows-Server
Set-ExecutionPolicy -Scope Process Bypass -Force
.\Install-OnlineStore.ps1 -ConnectionString "Server=localhost\SQLEXPRESS;Database=OnlineStoreDB;User Id=onlinestore;Password=YOUR_PASSWORD;TrustServerCertificate=True;MultipleActiveResultSets=true" -WithSampleData -StopDefaultWebSite
```

- `-WithSampleData` adds demo shops and products so you can try everything. Good for a test, never for the real shop.
- At the end the script prints the **admin e-mail and password**. **Save them.**
- Open http://localhost in your browser: you should see the shop.

## Part 5: Tell the site it is behind a tunnel

Open `C:\inetpub\OnlineStore\appsettings.Production.json` in Notepad (as Administrator). Find the `"Proxy"` block and make it exactly this:

```json
"Proxy": { "Enabled": true, "Preset": "", "ForwardedForHeader": "CF-Connecting-IP" },
```

Also set the shop name (inside `"Store"`): `"StoreName": "DailyGo Cambodia"`.

> **Important:** do **not** use `"Preset": "Cloudflare"` for a tunnel program on your own PC. That preset trusts only Cloudflare's own public addresses, but the tunnel program connects from your PC itself. With the preset the site would think every visitor is on plain HTTP and share one address, so cookies would not be secure and everyone would share the same log-in limit. The setting above is the right one for a local tunnel.

Save, then restart the site in PowerShell (Administrator):

```powershell
Import-Module WebAdministration; Restart-WebAppPool OnlineStore
```

## Part 6: Start the tunnel

```powershell
cloudflared tunnel --url http://localhost:80
```

After a few seconds it prints an address like `https://something-random.trycloudflare.com`. **That is your public test address.** Open it on your phone. Keep the window open: closing it stops the address.

To make e-mails, push notifications and sign-in links use that address, put it in `appsettings.Production.json` as `"PublicBaseUrl"` (inside `"Store"`), then restart as in Part 5. You must do this again whenever the address changes.

## Part 7: The first test (30 minutes)

Log in as the admin (the e-mail and password from Part 4). The first time, the site asks you to set up **two-step login** with an authenticator app on your phone.

Then try, on your phone and your PC:

1. **Look:** home page, the green brand banner, the logo, the top bar.
2. **Install as an app:** in Chrome or Edge choose *Install app* (phone: *Add to Home screen*). Check the icon and name.
3. **Buy something:** log in as a buyer, add to cart, check out with cash on delivery. The sample logins are `buyer@onlinestore.local`, `seller@onlinestore.local` and `greenmarket@onlinestore.local`; their random passwords are in the `"Seed"` block of `appsettings.Production.json` (the installer prints only the admin's). Or just click **Register** and make a new buyer.
4. **New features:** a pre-order product (Seller Center, edit a product), a bundle (Seller Center, Bundles), a gift card (Admin, Gift cards, make one; use it at checkout), a charity campaign (Admin, Charity; give money and supplies in the one form), VAT (Admin, Settings, VAT; Seller Center, VAT).
5. **Push notifications:** *My Profile, Notifications on this device*, turn on, send the test. On iPhone, add the shop to the Home Screen first.
6. **Languages:** switch to Khmer and Chinese and look at the new pages.

Write down anything that looks wrong and send it to me with a screenshot.

---

## Staying safe

- Anyone who has the address can open the site. Use sample data and a throw-away password. **Do not enter real customer data or your real bank account number.** (The bank details in the settings are shown on checkout pages.)
- Close the tunnel window when you are not testing. The address stops working at once.
- The sample accounts exist only because of `-WithSampleData`. Never use that option for the live shop.

## If something goes wrong

| You see | What to do |
|---|---|
| The installer says the **Hosting Bundle** is missing | Do 2b, then `net stop was /y` and `net start w3svc`, then run the installer again. |
| **HTTP Error 500.19** | The Hosting Bundle was installed before IIS. Run its installer again and choose **Repair**, then restart IIS as in 2b. |
| **HTTP Error 500.30** | Almost always the database login. Check the password, that mixed mode is on (2c step 3) and that `Server=localhost\SQLEXPRESS` is right. Look in **Event Viewer, Windows Logs, Application**. |
| The tunnel address shows **Error 1033** or **502** | The site is not answering on http://localhost. Open that first; fix it; the tunnel needs no change. |
| The page loads but **log-in fails or loops** | Part 5 was missed or has a typo (check the commas), or the app pool was not restarted. |
| **Push notifications** are not offered | Open the site through the `https://` tunnel address, not `http://localhost`. |

More in `DEPLOY-WINDOWS.md` (settings, e-mails, payments, backups, troubleshooting).

## Later: a fixed address

The quick tunnel's address changes every time. For a fixed address (for example `test.yourshop.com`) you need your own **domain name** (about $10 a year) and a **free Cloudflare account**: add the domain to Cloudflare, then create a *named tunnel* to `http://localhost:80`. The settings in Part 5 stay the same. When you move to a real server, use `DEPLOY-WINDOWS.md`.

## What has and has not been tested

I published this exact package, started it in production mode on a real SQL Server from an **empty database** (all migrations applied by themselves, the health check was healthy), put a stand-in for the tunnel in front of it (adding the same HTTPS and visitor-address headers), and checked log-in, cart, orders, gift cards and Charity in a browser, and that the log-in cookie is marked secure with the setting from Part 5.

**Not tested** (I cannot do these here): IIS and the installer on a real Windows PC, SQL Server Express, the Windows feature command in 2a, `winget`, and the Cloudflare tunnel itself. If a step does not match what you see, stop and send me the message and a screenshot.
