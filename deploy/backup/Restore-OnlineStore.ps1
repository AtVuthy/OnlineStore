<#
.SYNOPSIS
  Puts a backup set made by Backup-OnlineStore.ps1 back: the database and the files.

.DESCRIPTION
  THIS REPLACES THE LIVE DATABASE AND FILES. What it does, in order:
    1. checks the set (manifest and SHA-256 checksums); a damaged set is refused,
    2. asks you to type RESTORE,
    3. makes a safety backup of the current state first (skip with -SkipSafetyBackup),
    4. stops the web site (IIS application pool), restores the database, puts the files back, starts the site again.
  appsettings.Production.json is only put back with -IncludeSettings (use it on a NEW server; on the same server your current settings are normally right).
  Try this on a test server before you ever need it: a backup that has not been restored once is a hope, not a backup.

.EXAMPLE
  .\Restore-OnlineStore.ps1 -BackupSet D:\Backup\OnlineStore\2026-12-22_023000
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackupSet,
    [string]$InstallPath = 'C:\inetpub\OnlineStore',
    [string]$BackupPath = 'D:\Backup\OnlineStore',
    [string]$AppPool = 'OnlineStore',
    [string]$SqlConnectionString = '',
    [string]$HealthUrl = '',
    [switch]$IncludeSettings,
    [switch]$SkipSafetyBackup,
    [switch]$NoIis,
    [string]$ConfirmText = '',
    [string]$SqlProvider = ''          # for the tests
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'BackupLib.ps1')
if ($SqlProvider) { . $SqlProvider } else { . (Join-Path $PSScriptRoot 'SqlBackup.ps1') }

# 1. Is the set good?
$manifestFile = Join-Path $BackupSet 'manifest.json'
if (-not (Test-Path -LiteralPath $manifestFile)) { throw "$BackupSet is not a finished backup set (no manifest.json)." }
$manifest = Get-Content -LiteralPath $manifestFile -Raw | ConvertFrom-Json
foreach ($f in $manifest.files) {
    $path = Join-Path $BackupSet $f.name
    if (-not (Test-Path -LiteralPath $path)) { throw "The backup is missing $($f.name)." }
    if ((Get-FileSha256 -Path $path) -ne $f.sha256) { throw "$($f.name) is damaged (its checksum does not match). Use an older backup set." }
}
Write-Host "Backup set $(Split-Path -Leaf $BackupSet) from $($manifest.createdUtc) is complete and its checksums match."

# 2. Are you sure?
Write-Host ''
Write-Host "This will REPLACE the database '$($manifest.database)' and the site's files in $InstallPath with this backup." -ForegroundColor Yellow
Write-Host 'Everything that happened since the backup was made (orders, accounts, photos) will be lost.' -ForegroundColor Yellow
if ([string]::IsNullOrEmpty($ConfirmText)) { $ConfirmText = Read-Host 'Type RESTORE to continue' }      # asked only when -ConfirmText was not given
if ($ConfirmText -cne 'RESTORE') { Write-Host 'Cancelled. Nothing was changed.'; exit 3 }

$settingsFile = Join-Path $InstallPath 'appsettings.Production.json'
if (-not (Test-Path -LiteralPath $settingsFile) -and -not $IncludeSettings) { throw "Cannot find $settingsFile. On a new server add -IncludeSettings." }

# 3. A safety backup of what is there now
if (-not $SkipSafetyBackup) {
    Write-Host 'Making a safety backup of the current state first ...'
    & (Join-Path $PSScriptRoot 'Backup-OnlineStore.ps1') -InstallPath $InstallPath -BackupPath $BackupPath -SqlConnectionString $SqlConnectionString -SqlProvider $SqlProvider
    if ($LASTEXITCODE -ne 0) { throw 'The safety backup failed, so nothing was restored. Fix that first, or use -SkipSafetyBackup if you accept the risk.' }
}

# 4. Restore
if ($IncludeSettings -and -not (Test-Path -LiteralPath $settingsFile)) {
    # a new server: read the connection string from the backup itself
    $zip = [System.IO.Compression.ZipFile]::OpenRead((Join-Path $BackupSet 'files.zip'))
    try { $entry = $zip.GetEntry('appsettings.Production.json'); $json = (New-Object System.IO.StreamReader($entry.Open())).ReadToEnd() } finally { $zip.Dispose() }
    $connection = ($json | ConvertFrom-Json).ConnectionStrings.DefaultConnection
} else {
    $connection = (Get-Content -LiteralPath $settingsFile -Raw | ConvertFrom-Json).ConnectionStrings.DefaultConnection
}
$target = Get-SqlTarget -ConnectionString $connection
$context = New-BackupSqlContext -Target $target -ConnectionString $SqlConnectionString

$poolStopped = $false
$copyForSql = $null
try {
    if (-not $NoIis) {
        Import-Module WebAdministration -ErrorAction Stop
        Write-Host "Stopping the site (application pool $AppPool) ..."
        Stop-WebAppPool -Name $AppPool
        for ($i = 0; $i -lt 60 -and (Get-WebAppPoolState -Name $AppPool).Value -ne 'Stopped'; $i++) { Start-Sleep -Seconds 1 }
        $poolStopped = $true
    }

    $bak = Join-Path $BackupSet 'database.bak'
    $sqlFolder = Get-SqlBackupFolder -Context $context
    if ($sqlFolder) { $copyForSql = Join-Path $sqlFolder ("restore_{0}.bak" -f (New-BackupSetName)); Copy-Item -LiteralPath $bak -Destination $copyForSql; $bak = $copyForSql }
    Write-Host "Restoring the database $($target.Database) ..."
    Invoke-SqlRestore -Context $context -Path $bak
    Write-Host 'Database restored.'
    # On another server the site's database user is detached from its login: tie them together again.
    $appUser = Get-AppSqlUser -ConnectionString $connection -AppPool $AppPool
    try { Repair-SqlAppUser -Context $context -UserName $appUser; Write-Host "Database user '$appUser' checked." }
    catch { Write-Warning "Could not check the database user '$appUser': $($_.Exception.Message). If the site cannot connect, run in SSMS: USE [$($target.Database)]; ALTER USER [$appUser] WITH LOGIN = [$appUser];" }

    if (Test-Path -LiteralPath (Join-Path $BackupSet 'files.zip')) {
        $r = Expand-FilesArchive -ArchivePath (Join-Path $BackupSet 'files.zip') -InstallPath $InstallPath -IncludeSettings:$IncludeSettings
        Write-Host "Files restored: $($r.Restored)."
        foreach ($name in $r.Refused) { Write-Warning "Refused to write $name (it points outside the site folder)." }
    }
}
finally {
    if ($copyForSql -and (Test-Path -LiteralPath $copyForSql)) { Remove-Item -LiteralPath $copyForSql -Force -ErrorAction SilentlyContinue }
    if ($poolStopped) { Start-WebAppPool -Name $AppPool; Write-Host 'The site is started again.' }
}

if ($HealthUrl) {
    Write-Host "Checking $HealthUrl ..."
    $healthy = $false
    for ($i = 0; $i -lt 12 -and -not $healthy; $i++) {
        Start-Sleep -Seconds 5
        try { $healthy = (Invoke-WebRequest -Uri $HealthUrl -UseBasicParsing -TimeoutSec 20).StatusCode -eq 200 } catch { }
    }
    if ($healthy) { Write-Host 'The site answers /health: OK.' -ForegroundColor Green } else { Write-Warning 'The site did not answer /health in time. Look at the Windows Event Viewer and the site log.' }
}
Write-Host 'Restore finished. Log in and check a few orders and a product photo.' -ForegroundColor Green
