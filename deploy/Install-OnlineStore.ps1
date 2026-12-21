<#
.SYNOPSIS
    Installs or updates OnlineStore on Windows Server with IIS.

.DESCRIPTION
    Run in an elevated PowerShell window (Run as Administrator) from the folder that
    contains this script and the "app" folder. Safe to run again for updates: your
    settings (appsettings.Production.json), uploaded photos and login keys are kept.

.EXAMPLE
    # First install, SQL Server with a SQL login:
    .\Install-OnlineStore.ps1 -ConnectionString "Server=localhost;Database=OnlineStoreDB;User Id=onlinestore;Password=YourStrongPassword!;TrustServerCertificate=True;MultipleActiveResultSets=true" -HostName "shop.example.com"

.EXAMPLE
    # Update to a new version (keeps the existing settings):
    .\Install-OnlineStore.ps1
#>
[CmdletBinding()]
param(
    [string]$SiteName = "OnlineStore",
    [string]$InstallPath = "C:\inetpub\OnlineStore",
    [string]$HostName = "",
    [int]$Port = 80,
    [string]$ConnectionString = "",
    [string]$AdminEmail = "admin@onlinestore.local",
    [switch]$WithSampleData,
    [switch]$StopDefaultWebSite,
    [string]$SourcePath = (Join-Path $PSScriptRoot "app")
)

$ErrorActionPreference = "Stop"
function Step($text) { Write-Host ""; Write-Host "==> $text" -ForegroundColor Cyan }
function Ok($text) { Write-Host "    $text" -ForegroundColor Green }
function Warn($text) { Write-Host "    $text" -ForegroundColor Yellow }

# --- 0. Checks -------------------------------------------------------------------
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Please run this script in PowerShell opened with 'Run as Administrator'."
}
if (-not (Test-Path (Join-Path $SourcePath "OnlineStore.dll"))) {
    throw "Cannot find OnlineStore.dll in '$SourcePath'. Run the script from the extracted package folder."
}
$settingsFile = Join-Path $InstallPath "appsettings.Production.json"
$firstInstall = -not (Test-Path $settingsFile)
if ($firstInstall -and [string]::IsNullOrWhiteSpace($ConnectionString)) {
    throw "First install: please pass -ConnectionString (see DEPLOY-WINDOWS.md, step 2)."
}

# --- 1. IIS ----------------------------------------------------------------------
Step "Checking IIS"
if (Get-Command Install-WindowsFeature -ErrorAction SilentlyContinue) {
    $features = "Web-Server", "Web-Default-Doc", "Web-Static-Content", "Web-Http-Errors", "Web-Http-Logging",
                "Web-Stat-Compression", "Web-Dyn-Compression", "Web-Filtering", "Web-Mgmt-Console", "Web-WebSockets"
    $missing = $features | Where-Object { -not (Get-WindowsFeature $_).Installed }
    if ($missing) {
        Write-Host "    Installing: $($missing -join ', ')"
        Install-WindowsFeature -Name $missing | Out-Null
    }
    Ok "IIS is installed."
} else {
    Warn "Install-WindowsFeature not found (not Windows Server). Make sure IIS is enabled in 'Windows Features',"
    Warn "including Internet Information Services > World Wide Web Services > Application Development Features > WebSocket Protocol (for live charts and chat)."
}

# --- 2. .NET 10 Hosting Bundle -----------------------------------------------------
Step "Checking the ASP.NET Core 10 Hosting Bundle"
$ancm = Join-Path $env:ProgramFiles "IIS\Asp.Net Core Module\V2\aspnetcorev2.dll"
$runtimes = ""
try { $runtimes = (& dotnet --list-runtimes) -join "`n" } catch { }
if (-not (Test-Path $ancm) -or $runtimes -notmatch "Microsoft\.AspNetCore\.App 10\.") {
    Write-Host ""
    Write-Host "    The ASP.NET Core 10 Hosting Bundle is not installed." -ForegroundColor Red
    Write-Host "    1. Download 'Hosting Bundle' from https://dotnet.microsoft.com/download/dotnet/10.0"
    Write-Host "    2. Install it, then run:  net stop was /y ; net start w3svc"
    Write-Host "    3. Run this script again."
    exit 1
}
Ok "Hosting Bundle found."

Import-Module WebAdministration

# --- 3. Copy files ---------------------------------------------------------------
Step "Copying the application to $InstallPath"
New-Item -ItemType Directory -Force -Path $InstallPath | Out-Null
$poolPath = "IIS:\AppPools\$SiteName"
$offline = Join-Path $InstallPath "app_offline.htm"
if (Test-Path $poolPath) {
    # app_offline.htm makes IIS stop the app and release file locks during the update
    Set-Content -Path $offline -Value "<h1>Updating, back in a minute.</h1>" -Encoding UTF8
    Start-Sleep -Seconds 3
}
# Keep settings, uploads, login keys and logs from earlier installs
robocopy $SourcePath $InstallPath /E /R:2 /W:2 /NFL /NDL /NJH /NJS /NP `
    /XF appsettings.Production.json appsettings.Development.json app_offline.htm `
    /XD (Join-Path $SourcePath "App_Data") (Join-Path $SourcePath "logs") (Join-Path $SourcePath "wwwroot\uploads") | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy failed with exit code $LASTEXITCODE" }
Ok "Files copied."

# --- 4. Production settings --------------------------------------------------------
Step "Production settings"
$passwordsToShow = $null
if ($firstInstall) {
    function New-Password {
        # 16 random characters; always contains upper, lower, digit and symbol (Identity password rules)
        $chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#%*-_"
        $bytes = New-Object byte[] 12
        [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
        $body = -join ($bytes | ForEach-Object { $chars[$_ % $chars.Length] })
        return "Os" + $body + "7#"
    }
    $adminPassword = New-Password
    $settings = [ordered]@{
        ConnectionStrings = [ordered]@{ DefaultConnection = $ConnectionString }
        Seed = [ordered]@{
            SampleData = [bool]$WithSampleData
            AdminEmail = $AdminEmail
            AdminPassword = $adminPassword
            SellerPassword = (New-Password)
            BuyerPassword = (New-Password)
        }
        Store = [ordered]@{
            StoreName = "OnlineStore"
            DeliveryFee = 1.50
            FreeDeliveryThreshold = 30
            LowStockThreshold = 5
            MaxQuantityPerItem = 20
            BankName = "ABA Bank"
            BankAccountName = "Your company name"
            BankAccountNumber = "000 000 000"
            PublicBaseUrl = $(if ($HostName) { "https://$HostName" } else { "" })
            CommissionPercent = 10
            PayoutHoldDays = 7
            MinimumPayout = 10
            MaxSellerDiscountPercent = 100
            DriverCashLimit = 100
            DriverOfferMinutes = 10
            ReturnDays = 7          # keep this at or below PayoutHoldDays
            ReturnAnswerDays = 3
            InvoiceCompanyName = "Your company name"
            InvoiceAddress = ""
            InvoicePhone = ""
            InvoiceEmail = ""
            InvoiceTaxId = ""
            InvoiceFooter = ""
        }
        # Telegram stays off until you add your bot (see DEPLOY-WINDOWS.md, Step 7).
        # New accounts confirm their e-mail (once SMTP is filled in); admins and sellers must use two-step login.
        # Google / Facebook login stay off until you add their keys (see DEPLOY-WINDOWS.md, Step 7).
        Account = [ordered]@{ RequireConfirmedEmail = $true; RequireTwoFactorFor = "Admin,Seller"; Google = [ordered]@{ ClientId = ""; ClientSecret = "" }; Facebook = [ordered]@{ ClientId = ""; ClientSecret = "" } }
        Telegram = [ordered]@{ BotToken = ""; BotUsername = ""; UseWebhook = $false; WebhookSecret = [guid]::NewGuid().ToString("N") }
        # Card / KHQR stay off until you add your ABA PayWay or Bakong details (see DEPLOY-WINDOWS.md, Step 7).
        Payments = [ordered]@{
            Card = ""; Khqr = ""; PaymentTimeoutMinutes = 30
            SimulatorSecret = (New-Password)
            PayWay = [ordered]@{ BaseUrl = "https://checkout-sandbox.payway.com.kh"; MerchantId = ""; ApiKey = "" }
            Bakong = [ordered]@{ ApiUrl = "https://api-bakong.nbc.gov.kh"; Token = ""; AccountId = ""; AccountType = "Individual"; MerchantId = ""; AcquiringBank = ""; MerchantName = "OnlineStore"; MerchantCity = "Phnom Penh" }
        }
        Email = [ordered]@{ Host = ""; Port = 587; EnableSsl = $true; UserName = ""; Password = ""; From = "no-reply@yourshop.com"; FromName = "OnlineStore"; PickupDirectory = "" }
        Logging = [ordered]@{ LogLevel = [ordered]@{ Default = "Warning"; "Microsoft.AspNetCore" = "Warning" } }
    }
    $settings | ConvertTo-Json -Depth 5 | Set-Content -Path $settingsFile -Encoding UTF8
    $passwordsToShow = $adminPassword
    Ok "Created appsettings.Production.json (edit it later for the bank account, payments and e-mail)."
} else {
    Ok "Keeping existing appsettings.Production.json."
}

# --- 5. Application pool and folders -----------------------------------------------
Step "Application pool '$SiteName'"
if (-not (Test-Path $poolPath)) { New-WebAppPool -Name $SiteName | Out-Null }
Set-ItemProperty $poolPath -Name managedRuntimeVersion -Value ""          # "No Managed Code"
Set-ItemProperty $poolPath -Name processModel.identityType -Value ApplicationPoolIdentity
Set-ItemProperty $poolPath -Name processModel.loadUserProfile -Value $true
Set-ItemProperty $poolPath -Name startMode -Value AlwaysRunning
Ok "App pool ready (No Managed Code, ApplicationPoolIdentity)."

$identity = "IIS AppPool\$SiteName"
foreach ($dir in "App_Data\keys", "App_Data\driver-documents", "App_Data\voice", "App_Data\returns", "wwwroot\uploads\products", "wwwroot\uploads\guides", "logs") {
    $full = Join-Path $InstallPath $dir
    New-Item -ItemType Directory -Force -Path $full | Out-Null
    icacls $full /grant "${identity}:(OI)(CI)M" /T /Q | Out-Null
}
icacls $InstallPath /grant "${identity}:(OI)(CI)RX" /T /Q | Out-Null
icacls $settingsFile /inheritance:r /grant "${identity}:R" /grant "Administrators:F" /grant "SYSTEM:F" /Q | Out-Null
Ok "Permissions set (read for the app, write only for uploads, keys, driver ID photos, voice messages, return photos and logs)."

# --- 6. Website ------------------------------------------------------------------
Step "Website '$SiteName'"
if ($StopDefaultWebSite -and (Get-Website -Name "Default Web Site" -ErrorAction SilentlyContinue)) {
    Stop-Website -Name "Default Web Site"
    Set-ItemProperty "IIS:\Sites\Default Web Site" -Name serverAutoStart -Value $false
    Ok "Stopped 'Default Web Site'."
}
if (-not (Get-Website -Name $SiteName -ErrorAction SilentlyContinue)) {
    New-Website -Name $SiteName -PhysicalPath $InstallPath -ApplicationPool $SiteName -Port $Port -HostHeader $HostName | Out-Null
    Ok "Created website on port $Port $(if ($HostName) { "for $HostName" })."
} else {
    Set-ItemProperty "IIS:\Sites\$SiteName" -Name physicalPath -Value $InstallPath
    Ok "Website already exists; files updated."
}
if (Test-Path $offline) { Remove-Item $offline -Force }
Restart-WebAppPool -Name $SiteName -ErrorAction SilentlyContinue
Start-Website -Name $SiteName -ErrorAction SilentlyContinue

# --- 7. Firewall -----------------------------------------------------------------
if (-not (Get-NetFirewallRule -DisplayName "OnlineStore HTTP/HTTPS" -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName "OnlineStore HTTP/HTTPS" -Direction Inbound -Protocol TCP -LocalPort $Port, 443 -Action Allow | Out-Null
    Ok "Firewall opened for ports $Port and 443."
}

# --- 8. Smoke test ---------------------------------------------------------------
Step "Testing the site (first start creates the database, this can take ~30 seconds)"
$url = "http://localhost:$Port/"
$headers = @{}
if ($HostName) { $headers["Host"] = $HostName }
$okResponse = $false
for ($i = 0; $i -lt 12 -and -not $okResponse; $i++) {
    try {
        $r = Invoke-WebRequest -Uri $url -Headers $headers -UseBasicParsing -TimeoutSec 60
        if ($r.StatusCode -eq 200) { $okResponse = $true }
    } catch { Start-Sleep -Seconds 5 }
}
if ($okResponse) {
    Ok "The site responds at $url"
} else {
    Warn "The site did not answer yet. Check the Windows Event Viewer (Application log, source 'IIS AspNetCore Module V2')"
    Warn "or set stdoutLogEnabled=""true"" in $InstallPath\web.config and look in $InstallPath\logs."
}

Write-Host ""
Write-Host "Done." -ForegroundColor Green
if ($passwordsToShow) {
    Write-Host ""
    Write-Host "  Admin login:    $AdminEmail" -ForegroundColor Yellow
    Write-Host "  Admin password: $passwordsToShow" -ForegroundColor Yellow
    Write-Host "  Save this password now, then sign in and change it if you like."
    Write-Host "  (It is also stored in $settingsFile)"
    Write-Host "  At the first login you set up two-step login: have an authenticator app on your phone"
    Write-Host "  (Google Authenticator or Microsoft Authenticator) and keep the recovery codes it shows."
}
Write-Host ""
Write-Host "  Next: add HTTPS (DEPLOY-WINDOWS.md, step 5) and set your bank account in appsettings.Production.json."
Write-Host "  And set up nightly backups (they are not on yet): backup\Register-BackupTask.ps1, see DEPLOY-WINDOWS.md > Backups." -ForegroundColor Yellow
