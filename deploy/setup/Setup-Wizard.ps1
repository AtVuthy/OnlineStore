<#
.SYNOPSIS
    Does everything for OnlineStore-Setup.exe: IIS, the .NET Hosting Bundle, the database, the website.
    Can also be run by hand:  .\Setup-Wizard.ps1 -ParamsFile my-answers.json

.DESCRIPTION
    Reads the answers from a JSON file (the Setup.exe writes it from its form):
      SiteName, InstallPath, Port, HostName, AdminEmail, SampleData (true/false), StopDefaultWebSite (true/false), CloudflareTunnel (true/false),
      DbMode      "auto"  = create the database on a SQL Server, and let the website log in with its own Windows account (no password), or
                  "conn"  = use the connection string in ConnectionString (another SQL Server)
      SqlServer (default localhost\SQLEXPRESS), DbName (default OnlineStoreDB), SqlAdminUser / SqlAdminPassword (only when your Windows account is not a SQL Server administrator),
      ConnectionString (only for DbMode "conn").
    On an UPDATE (the site is already installed) the database answers are not needed: settings, photos and data are kept.
    Everything is written to the log file.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ParamsFile,
    [string]$LogFile = "",
    [switch]$Pause
)

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
if ($LogFile) { try { Start-Transcript -Path $LogFile -Append | Out-Null } catch { } }

function Step($text) { Write-Host ""; Write-Host "==> $text" -ForegroundColor Cyan }
function Ok($text) { Write-Host "    $text" -ForegroundColor Green }
function Warn($text) { Write-Host "    $text" -ForegroundColor Yellow }
function Value($obj, $name, $default) {
    $v = $obj.$name
    if ($null -eq $v -or ($v -is [string] -and $v.Trim() -eq "")) { return $default }
    return $v
}
function AsBool($v) { return ($v -eq $true -or "$v" -match '^(true|1|yes)$') }

$failed = $false
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $p = Get-Content -Raw -Path $ParamsFile | ConvertFrom-Json

    $siteName = [string](Value $p "SiteName" "OnlineStore")
    $installPath = [string](Value $p "InstallPath" "C:\inetpub\OnlineStore")
    $port = [int](Value $p "Port" 80)
    $hostName = [string](Value $p "HostName" "")
    $adminEmail = [string](Value $p "AdminEmail" "admin@onlinestore.local")
    $sampleData = AsBool (Value $p "SampleData" $false)
    $stopDefault = AsBool (Value $p "StopDefaultWebSite" $false)
    $tunnel = AsBool (Value $p "CloudflareTunnel" $false)
    $dbMode = [string](Value $p "DbMode" "auto")
    $sqlServer = [string](Value $p "SqlServer" "localhost\SQLEXPRESS")
    $dbName = [string](Value $p "DbName" "OnlineStoreDB")
    $sqlAdminUser = [string](Value $p "SqlAdminUser" "")
    $sqlAdminPassword = [string](Value $p "SqlAdminPassword" "")
    $connectionString = [string](Value $p "ConnectionString" "")

    if ($siteName -notmatch '^[A-Za-z0-9_.-]{1,40}$') { throw "The site name may only use letters, numbers, dot, dash and underscore (no spaces)." }
    if ($dbName -notmatch '^[A-Za-z0-9_]{1,60}$') { throw "The database name may only use letters, numbers and underscore." }
    if ($port -lt 1 -or $port -gt 65535) { throw "The port must be a number from 1 to 65535." }

    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw "This must run as Administrator." }

    Write-Host "OnlineStore setup - $(Get-Date -Format 'yyyy-MM-dd HH:mm')" -ForegroundColor Cyan
    $os = (Get-CimInstance Win32_OperatingSystem).Caption
    Write-Host "  Windows: $os"
    $settingsFile = Join-Path $installPath "appsettings.Production.json"
    $update = Test-Path $settingsFile
    if ($update) { Ok "The site is already installed in ${installPath}: this is an UPDATE. Your settings, photos and data are kept." }

    # --- 1. IIS ---------------------------------------------------------------------
    Step "1/5  Turning on IIS (the web server of Windows)"
    if (Get-Command Install-WindowsFeature -ErrorAction SilentlyContinue) {
        $features = "Web-Server", "Web-Default-Doc", "Web-Static-Content", "Web-Http-Errors", "Web-Http-Logging", "Web-Stat-Compression",
                    "Web-Dyn-Compression", "Web-Filtering", "Web-Mgmt-Console", "Web-WebSockets", "Web-Scripting-Tools"
        $missing = @($features | Where-Object { -not (Get-WindowsFeature $_).Installed })
        if ($missing.Count -gt 0) { Write-Host "    Installing: $($missing -join ', ')"; Install-WindowsFeature -Name $missing | Out-Null }
    } else {
        $names = "IIS-WebServerRole", "IIS-WebServer", "IIS-CommonHttpFeatures", "IIS-DefaultDocument", "IIS-StaticContent", "IIS-HttpErrors", "IIS-HttpLogging",
                 "IIS-RequestFiltering", "IIS-ApplicationDevelopment", "IIS-WebSockets", "IIS-ManagementConsole", "IIS-ManagementScriptingTools"
        $off = @($names | Where-Object { (Get-WindowsOptionalFeature -Online -FeatureName $_ -ErrorAction SilentlyContinue).State -ne "Enabled" })
        if ($off.Count -gt 0) {
            Write-Host "    Turning on: $($off -join ', ')"
            try { Enable-WindowsOptionalFeature -Online -All -NoRestart -FeatureName $off | Out-Null }
            catch { throw "Windows could not turn on IIS ($($_.Exception.Message)). IIS is not part of every Windows edition (for example some Home editions). Use Windows 10/11 Pro, or Windows Server." }
        }
    }
    Ok "IIS is on."

    # --- 2. Hosting Bundle ----------------------------------------------------------
    Step "2/5  The .NET 10 Hosting Bundle (lets IIS run the site)"
    function Test-Hosting {
        $ancm = Join-Path $env:ProgramFiles "IIS\Asp.Net Core Module\V2\aspnetcorev2.dll"
        $runtimes = ""
        $dotnet = Join-Path $env:ProgramFiles "dotnet\dotnet.exe"
        if (Test-Path $dotnet) { try { $runtimes = (& $dotnet --list-runtimes) -join "`n" } catch { } }
        return ((Test-Path $ancm) -and ($runtimes -match "Microsoft\.AspNetCore\.App 10\."))
    }
    if (Test-Hosting) { Ok "Already installed." }
    else {
        $exe = Join-Path $env:TEMP "dotnet-hosting-10-win.exe"
        Write-Host "    Downloading it from Microsoft (about 100 MB)..."
        try { Invoke-WebRequest -Uri "https://aka.ms/dotnet/10.0/dotnet-hosting-win.exe" -OutFile $exe -UseBasicParsing }
        catch { throw "Could not download the .NET Hosting Bundle ($($_.Exception.Message)). Download 'Hosting Bundle' from https://dotnet.microsoft.com/download/dotnet/10.0 , install it, then run this setup again." }
        Write-Host "    Installing it (about a minute)..."
        $proc = Start-Process -FilePath $exe -ArgumentList "/install", "/quiet", "/norestart" -Wait -PassThru
        if ($proc.ExitCode -ne 0 -and $proc.ExitCode -ne 3010) { throw "The Hosting Bundle installer stopped with code $($proc.ExitCode). Install it by hand from https://dotnet.microsoft.com/download/dotnet/10.0 and run this setup again." }
        & net stop was /y 2>&1 | Out-Null
        & net start w3svc 2>&1 | Out-Null
        # this window does not know the new program folders yet
        $env:Path = [Environment]::GetEnvironmentVariable("Path", "Machine") + ";" + [Environment]::GetEnvironmentVariable("Path", "User")
        if (-not (Test-Hosting)) { throw "The Hosting Bundle was installed but is not visible yet. Restart the PC and run this setup again." }
        Ok "Installed."
    }

    Import-Module WebAdministration

    # --- 3. Application pool + database ---------------------------------------------
    Step "3/5  The database"
    $poolPath = "IIS:\AppPools\$siteName"
    if (-not (Test-Path $poolPath)) { New-WebAppPool -Name $siteName | Out-Null }
    Set-ItemProperty $poolPath -Name managedRuntimeVersion -Value ""
    Set-ItemProperty $poolPath -Name processModel.identityType -Value ApplicationPoolIdentity
    if ($update) {
        Ok "Update: the database is kept as it is (the site upgrades its tables when it starts)."
    }
    elseif ($dbMode -eq "conn") {
        if ([string]::IsNullOrWhiteSpace($connectionString)) { throw "Please enter the connection string of your SQL Server." }
        Ok "Using the connection string you entered."
    }
    else {
        Write-Host "    SQL Server: $sqlServer   Database: $dbName"
        if ($sqlAdminUser) { $cs = "Server=$sqlServer;Database=master;User Id=$sqlAdminUser;Password=$sqlAdminPassword;TrustServerCertificate=True;Connect Timeout=20" }
        else { $cs = "Server=$sqlServer;Database=master;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=20" }
        $login = "IIS APPPOOL\$siteName"
        try {
            $cn = New-Object System.Data.SqlClient.SqlConnection $cs
            $cn.Open()
            function Run-Sql($c, $text) { $cmd = $c.CreateCommand(); $cmd.CommandText = $text; $cmd.CommandTimeout = 120; [void]$cmd.ExecuteNonQuery() }
            Run-Sql $cn "IF DB_ID(N'$dbName') IS NULL CREATE DATABASE [$dbName];"
            Run-Sql $cn "IF SUSER_ID(N'$login') IS NULL CREATE LOGIN [$login] FROM WINDOWS;"
            $cn.ChangeDatabase($dbName)
            Run-Sql $cn "IF DATABASE_PRINCIPAL_ID(N'$login') IS NULL CREATE USER [$login] FOR LOGIN [$login];"
            # db_owner: the site creates and upgrades its own tables when it starts.
            Run-Sql $cn "ALTER ROLE db_owner ADD MEMBER [$login];"
            $cn.Close()
        }
        catch {
            $msg = $_.Exception.Message
            if ($msg -match "permission|denied|not able to access|Login failed") {
                throw "SQL Server refused: $msg`n    Your Windows account is not an administrator of SQL Server. Fix: see SETUP-EXE-GUIDE.md ('SQL Server says no permission'), or type a SQL administrator (for example sa) and its password on the database page of the setup."
            }
            throw "Could not reach SQL Server '$sqlServer': $msg`n    Is SQL Server (or SQL Server Express) installed and running? The default name is localhost\SQLEXPRESS."
        }
        $connectionString = "Server=$sqlServer;Database=$dbName;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true"
        Ok "Database '$dbName' is ready. The website logs in with its own Windows account ($login): no database password to remember."
    }

    # --- 4. The website (the existing installer does the real work) ------------------
    Step "4/5  Installing the website (files, IIS site, permissions, first start)"
    $args2 = @{ SiteName = $siteName; InstallPath = $installPath; Port = $port; AdminEmail = $adminEmail; SourcePath = (Join-Path $here "app") }
    if ($hostName) { $args2.HostName = $hostName }
    if (-not $update) { $args2.ConnectionString = $connectionString }
    if ($sampleData -and -not $update) { $args2.WithSampleData = $true }
    if ($stopDefault) { $args2.StopDefaultWebSite = $true }
    $env:Path = [Environment]::GetEnvironmentVariable("Path", "Machine") + ";" + [Environment]::GetEnvironmentVariable("Path", "User")
    $global:LASTEXITCODE = 0
    & (Join-Path $here "Install-OnlineStore.ps1") @args2
    if ($LASTEXITCODE -ne 0) { throw "The website installer stopped (code $LASTEXITCODE). The messages above say why." }

    # --- 5. Cloudflare tunnel setting ---------------------------------------------------
    Step "5/5  Final touches"
    if ($tunnel -and -not $update) {
        $s = Get-Content -Raw -Path $settingsFile | ConvertFrom-Json
        $proxy = [pscustomobject]@{ Enabled = $true; Preset = ""; ForwardedForHeader = "CF-Connecting-IP" }
        if ($s.PSObject.Properties.Name -contains "Proxy") { $s.Proxy = $proxy } else { $s | Add-Member -NotePropertyName Proxy -NotePropertyValue $proxy }
        $s | ConvertTo-Json -Depth 8 | Set-Content -Path $settingsFile -Encoding UTF8
        Restart-WebAppPool -Name $siteName -ErrorAction SilentlyContinue
        Ok "Set up for a free Cloudflare tunnel on this PC."
    }
    New-Item -Path "HKLM:\Software\OnlineStore" -Force | Out-Null
    Set-ItemProperty -Path "HKLM:\Software\OnlineStore" -Name InstallPath -Value $installPath
    Set-ItemProperty -Path "HKLM:\Software\OnlineStore" -Name SiteName -Value $siteName
    Set-ItemProperty -Path "HKLM:\Software\OnlineStore" -Name Port -Value $port
    Ok "Done. Open http://localhost$(if ($port -ne 80) { ':' + $port })/"
}
catch {
    $failed = $true
    Write-Host ""
    Write-Host "SETUP DID NOT FINISH" -ForegroundColor Red
    Write-Host "  $($_.Exception.Message)" -ForegroundColor Red
    if ($LogFile) { Write-Host "  The full log is in: $LogFile" -ForegroundColor Yellow }
}
finally {
    if ($LogFile) { try { Stop-Transcript | Out-Null } catch { } }
    if ($Pause) { Write-Host ""; Read-Host "Press Enter to close this window" | Out-Null }
}
if ($failed) { exit 1 } else { exit 0 }
