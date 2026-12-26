# Install OnlineStore with OnlineStore-Setup.exe

`OnlineStore-Setup.exe` puts the shop on a Windows PC or a Windows server with **IIS**. You answer a few questions and it does the rest.
It works the same on your own PC (for testing) and on a server.

**What it does for you**

1. Turns on **IIS** (the web server of Windows) and WebSockets (live dashboards and chat).
2. Installs the **.NET 10 Hosting Bundle** (downloaded from Microsoft, needs the internet).
3. Creates the **database** on your SQL Server. The website logs in with its own Windows account, so there is **no database password** to remember or leak.
4. Installs the **website**, creates the admin account with a **random password**, and starts it.
5. Run it again later = **update**: your settings, photos, orders and database are kept.

**What it does not do:** it does not install SQL Server (install the free **SQL Server Express** first), and it does not set up your domain name or HTTPS (see `DEPLOY-WINDOWS.md`, step 5). For a test from your phone use the free Cloudflare tunnel (see below).

---

## What you need

- Windows **10/11 Pro** or **Windows Server**, and you are an administrator. (Some Home editions have no IIS: the setup will tell you.)
- **SQL Server or SQL Server Express** already installed (default name `localhost\SQLEXPRESS`). Free download: https://www.microsoft.com/sql-server/sql-server-downloads , choose Express, **Basic**.
- Internet during the install.
- About 5 GB of free disk and about 10 minutes.

## Step 1: Download

1. On GitHub open your repository, then **Actions**, then **Build the Windows package**.
2. Open the newest green run. At the bottom under **Artifacts** download **OnlineStore-Setup**.
3. Extract the zip. You get `OnlineStore-Setup.exe` and this guide.

## Step 2: Run it

1. **Double-click `OnlineStore-Setup.exe`.**
2. Windows may show a blue box **"Windows protected your PC"** (the file is not signed with a paid certificate). Click **More info**, then **Run anyway**. Then click **Yes** on the "Do you want to allow this app" question.
3. Click **Next** and answer:
   - **The website:** the suggested answers are fine for a test (name `OnlineStore`, folder `C:\inetpub\OnlineStore`, port `80`). For a real server type your **domain name**.
   - **Options:** tick *demo shops and products* only for a test. Tick the Cloudflare option if you will open the site from your phone with the free tunnel.
   - **The database:** choose **SQL Server on this computer** (recommended). Keep `localhost\SQLEXPRESS` and `OnlineStoreDB`. Leave the two "administrator" boxes **empty** unless Windows says "no permission".
   - If your SQL Server is on **another computer**, choose the second option and paste the connection string.
4. Click **Install**. A **black window** opens and shows the five steps. **Do not close it.**
5. At the end the black window shows the **admin e-mail and password**. **Write them down.** (They are also saved in `appsettings.Production.json` in the install folder.) Press Enter to close the window, then click **Finish**.

## Step 3: Open the shop

- Open http://localhost in your browser (or `http://localhost:PORT` if you changed the port).
- Sign in as the admin with the e-mail and password from the black window.
- The first time, the site asks you to set up **two-step login**: have **Google Authenticator** or **Microsoft Authenticator** on your phone, and keep the **recovery codes** it shows.
- Then set the **bank account**, **e-mail (SMTP)** and the invite bonuses under **Admin > Settings**. Payments, Google/Facebook/SMS keys are in `DEPLOY-WINDOWS.md` step 7.

## Test from your phone (free tunnel)

1. In PowerShell: `winget install --id Cloudflare.cloudflared` (once; reopen PowerShell afterwards).
2. Run: `cloudflared tunnel --url http://localhost:80` (use your port).
3. It prints an address like `https://something.trycloudflare.com`. Open it on your phone. Keep the window open. The address changes each time.
4. If you ticked the Cloudflare option in the setup, the site already knows about the tunnel. If not, see `TEST-ON-MY-PC.md`, Part 5.

This is for **testing**. For real customers use a real domain with HTTPS (`DEPLOY-WINDOWS.md`).

---

## Update to a new version

1. **Make a backup first.** Copy the install folder and make a SQL Server backup (or use the backup scripts in the `backup` folder, see `DEPLOY-WINDOWS.md`, Backups).
2. Download the newest **OnlineStore-Setup** from GitHub (Step 1) and double-click it again.
3. It says **"already installed ... this will UPDATE it"**. Click through. It asks no questions, stops the site for a moment, replaces the program files and starts it again.
4. The new database tables and indexes are created automatically when the site starts.

**Going back:** stop the site, put the backed-up folder back, and restore the database backup (not only the files).

## Remove it

**Settings > Apps > OnlineStore** (or Control Panel > Uninstall). This removes the **IIS website and its application pool**. It does **not** delete your shop folder, photos or database, so you cannot lose the shop by accident. Delete them yourself if you really want to.

## Many PCs, no questions (advanced)

```
OnlineStore-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES /Port=80 /SqlServer=localhost\SQLEXPRESS /DbName=OnlineStoreDB /AdminEmail=admin@myshop.com
```

Other answers: `/SiteName=` `/InstallPath=` `/HostName=` `/SampleData=1` `/StopDefaultWebSite=1` `/CloudflareTunnel=1` `/DbMode=conn /ConnectionString="..."`.

---

## Problems

**Where is the log?** `C:\Program Files\OnlineStore Setup\setup-log.txt` (everything the black window showed). If you ask for help, send the last 50 lines. **Remove any password first.**

**"Windows protected your PC"** : click **More info > Run anyway**. It appears because the file is not signed.

**"SQL Server says no permission" / "Login failed"** : your Windows account is not an administrator of SQL Server (SQL Server 2022 Express does not add you by default). Two fixes:

- *Easiest:* in the setup, on the database page, type a SQL administrator login (for example `sa`) and its password. This works only if SQL Server accepts SQL logins: in SSMS right-click the server, **Properties > Security > SQL Server and Windows authentication mode**, OK, then restart the SQL Server service.
- *Or give your Windows account admin rights* (Microsoft's own procedure). In **Command Prompt as Administrator**:

```
net stop MSSQL$SQLEXPRESS
net start MSSQL$SQLEXPRESS /f /mSQLCMD
sqlcmd -S .\SQLEXPRESS -E -Q "IF SUSER_ID('%USERDOMAIN%\%USERNAME%') IS NULL CREATE LOGIN [%USERDOMAIN%\%USERNAME%] FROM WINDOWS; ALTER SERVER ROLE sysadmin ADD MEMBER [%USERDOMAIN%\%USERNAME%]"
net stop MSSQL$SQLEXPRESS
net start MSSQL$SQLEXPRESS
```

Then run the setup again.

**"Could not reach SQL Server"** : check the name. Open **Services** and look for *SQL Server (SQLEXPRESS)*: it must be *Running*.

**"Could not download the .NET Hosting Bundle"** : download **Hosting Bundle** from https://dotnet.microsoft.com/download/dotnet/10.0 , install it, run the setup again.

**"Windows could not turn on IIS"** : your Windows edition has no IIS (some Home editions). Use Windows Pro or Windows Server.

**Port 80 is in use** : tick *Stop the Default Web Site* in the options, or choose another port such as `8080`.

**The page shows an error right after install** : wait 30 seconds (the first start creates the database tables) and refresh. If it stays, in `C:\inetpub\OnlineStore` open `web.config`, set `stdoutLogEnabled="true"`, reload the page and read the newest file in the `logs` folder.

**Forgot the admin password** : open `appsettings.Production.json` in the install folder (as Administrator) and read `Seed > AdminPassword`. If you changed it in the site, use the *Forgot password* link on the login page.
