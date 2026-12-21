<#
.SYNOPSIS
  Backs up the OnlineStore: the database, and the files that are not in it.

.DESCRIPTION
  One run makes one "set" folder inside -BackupPath, named like 2026-12-22_023000:
      database.bak   the SQL Server database (compressed when the edition allows it, checked with RESTORE VERIFYONLY)
      files.zip      App_Data (encryption keys, voice messages, return photos, drivers' ID photos), wwwroot\uploads (product
                     photos) and appsettings.Production.json (it holds passwords: keep the backup folder private)
      manifest.json  sizes and SHA-256 checksums; written last, so a set without it is a failed run
  Then it removes sets older than -KeepDays (the newest -KeepMin are always kept), optionally copies the set to -OffsiteFolder,
  and writes App_Data\backup-status.json, which the web site reads (Admin dashboard, /health, e-mail when a backup is overdue).

  Run it by hand once to try it, then let Register-BackupTask.ps1 run it every night.
  Exit code 0 = good backup, 1 = failed (the reason is in backup.log and in the status file), 2 = another backup is still running.

.EXAMPLE
  .\Backup-OnlineStore.ps1 -BackupPath D:\Backup\OnlineStore -OffsiteFolder \\nas\backups\onlinestore
#>
[CmdletBinding()]
param(
    [string]$InstallPath = 'C:\inetpub\OnlineStore',
    [string]$BackupPath = 'D:\Backup\OnlineStore',
    [string]$OffsiteFolder = '',
    [int]$KeepDays = 14,
    [int]$KeepMin = 3,
    [string]$SqlConnectionString = '',
    [string]$StatusFile = '',
    [switch]$SkipFiles,
    [string]$SqlProvider = ''          # for the tests: a script that defines the SQL functions instead of SqlBackup.ps1
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'BackupLib.ps1')
if ($SqlProvider) { . $SqlProvider } else { . (Join-Path $PSScriptRoot 'SqlBackup.ps1') }

if (-not $StatusFile) { $StatusFile = Join-Path (Join-Path $InstallPath 'App_Data') 'backup-status.json' }
if (-not (Test-Path -LiteralPath $BackupPath)) { $null = New-Item -ItemType Directory -Path $BackupPath -Force }
$logFile = Join-Path $BackupPath 'backup.log'

function Write-Log {
    param([string]$Message, [string]$Level = 'INFO')
    $line = '{0} [{1}] {2}' -f (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'), $Level, $Message
    if ($Level -eq 'WARN') { Write-Warning $Message } else { Write-Host $line }
    try {
        if ((Test-Path -LiteralPath $logFile) -and (Get-Item -LiteralPath $logFile).Length -gt 2MB) { Move-Item -LiteralPath $logFile -Destination "$logFile.old" -Force }
        Add-Content -LiteralPath $logFile -Value $line -Encoding UTF8
    } catch { }
}

# One backup at a time. A lock file older than 6 hours is a crashed run and is taken over.
$lockFile = Join-Path $BackupPath 'backup.lock'
if ((Test-Path -LiteralPath $lockFile) -and ((Get-Item -LiteralPath $lockFile).LastWriteTime -gt (Get-Date).AddHours(-6))) {
    Write-Log 'Another backup is still running (backup.lock). Nothing was done.' 'WARN'
    exit 2
}
Set-Content -LiteralPath $lockFile -Value ("{0} {1}" -f $PID, (Get-Date).ToString('o'))

$started = Get-Date
$setName = New-BackupSetName -Now $started
$setPath = Join-Path $BackupPath $setName
$tempBak = $null
$exit = 0
try {
    Write-Log "Backup $setName started."
    $settingsFile = Join-Path $InstallPath 'appsettings.Production.json'
    if (-not (Test-Path -LiteralPath $settingsFile)) { throw "Cannot find $settingsFile. Is -InstallPath right?" }
    $connection = (Get-Content -LiteralPath $settingsFile -Raw | ConvertFrom-Json).ConnectionStrings.DefaultConnection
    $target = Get-SqlTarget -ConnectionString $connection
    Write-Log "Database $($target.Database) on $($target.Server)."
    if (Test-SameDrive $BackupPath $InstallPath) {
        Write-Log "The backups are on the same drive as the site. If that disk fails, the backups are lost too. Use another disk, a network share, or -OffsiteFolder." 'WARN'
    }
    if (-not (Test-LocalSqlServer $target.Server)) {
        Write-Log "SQL Server is on another computer ($($target.Server)). The database backup is written there; if this fails, run this script on the SQL Server computer." 'WARN'
    }

    $null = New-Item -ItemType Directory -Path $setPath -Force
    $context = New-BackupSqlContext -Target $target -ConnectionString $SqlConnectionString
    $sqlFolder = Get-SqlBackupFolder -Context $context
    $bakInSet = Join-Path $setPath 'database.bak'
    $bakFile = if ($sqlFolder) { Join-Path $sqlFolder ("{0}_{1}.bak" -f $target.Database, $setName) } else { $bakInSet }
    if ($sqlFolder) { $tempBak = $bakFile }

    $compressed = Invoke-SqlBackup -Context $context -Path $bakFile -Label "OnlineStore $setName"
    if (-not (Test-Path -LiteralPath $bakFile)) { throw "SQL Server reported success but $bakFile is not visible from this computer." }
    Invoke-SqlVerify -Context $context -Path $bakFile
    Write-Log ("Database backup done and verified ({0}{1})." -f (Format-Bytes (Get-Item -LiteralPath $bakFile).Length), $(if ($compressed) { ', compressed' } else { '' }))
    if ($bakFile -ne $bakInSet) { Move-Item -LiteralPath $bakFile -Destination $bakInSet -Force; $tempBak = $null }

    $filesBytes = 0
    $manifestFiles = @([ordered]@{ name = 'database.bak'; bytes = (Get-Item -LiteralPath $bakInSet).Length; sha256 = (Get-FileSha256 -Path $bakInSet) })
    if (-not $SkipFiles) {
        $archive = New-FilesArchive -InstallPath $InstallPath -ArchivePath (Join-Path $setPath 'files.zip')
        $filesBytes = $archive.Bytes
        Write-Log ("Files backed up: {0} files, {1}." -f $archive.FileCount, (Format-Bytes $archive.Bytes))
        foreach ($s in $archive.Skipped) { Write-Log "Could not read $s (in use?). It is not in this backup." 'WARN' }
        $manifestFiles += [ordered]@{ name = 'files.zip'; bytes = $archive.Bytes; sha256 = (Get-FileSha256 -Path $archive.Path) }
    }

    # The manifest is written last: a set without one is a failed run.
    Write-JsonFileAtomic -Path (Join-Path $setPath 'manifest.json') -Object ([ordered]@{
        schema = 1; createdUtc = $started.ToUniversalTime().ToString('o'); host = [System.Environment]::MachineName
        database = $target.Database; compressed = $compressed; verified = $true; files = $manifestFiles
    })

    $offsiteOk = $false
    if ($OffsiteFolder) {
        try {
            $copy = Copy-BackupSetOffsite -SetPath $setPath -OffsiteFolder $OffsiteFolder
            $offsiteOk = $true
            Write-Log "Copied to $copy and checked."
            $null = Remove-OldBackupSets -Path $OffsiteFolder -KeepDays $KeepDays -KeepMin $KeepMin
        } catch {
            Write-Log "The copy to $OffsiteFolder failed: $($_.Exception.Message)" 'WARN'
        }
    }

    $removed = @(Remove-OldBackupSets -Path $BackupPath -Now $started -KeepDays $KeepDays -KeepMin $KeepMin)   # @() because a function that finds nothing returns nothing, not an empty list
    if ($removed.Count -gt 0) { Write-Log ("Removed old backups: {0}." -f ($removed -join ', ')) }
    $count = @(Get-BackupSets -Path $BackupPath | Where-Object { $_.Complete }).Count

    $message = 'OK'
    if ($OffsiteFolder -and -not $offsiteOk) { $message = 'Backup made, but the copy to the offsite folder failed.' }
    elseif (-not $OffsiteFolder) { $message = 'OK (no offsite copy)' }
    $null = Write-BackupStatus -Path $StatusFile -Ok $true -Message $message -Now (Get-Date) -Set $setName -DatabaseBytes (Get-Item -LiteralPath $bakInSet).Length `
        -FilesBytes $filesBytes -Verified $true -OffsiteConfigured ([bool]$OffsiteFolder) -OffsiteOk $offsiteOk `
        -DurationSeconds ([int]((Get-Date) - $started).TotalSeconds) -Sets $count -KeepDays $KeepDays
    Write-Log "Backup $setName finished: $message"
}
catch {
    $exit = 1
    $reason = $_.Exception.Message
    Write-Log "Backup FAILED: $reason" 'ERROR'
    try { if (Test-Path -LiteralPath $setPath) { Remove-Item -LiteralPath $setPath -Recurse -Force } } catch { }
    try { if ($tempBak -and (Test-Path -LiteralPath $tempBak)) { Remove-Item -LiteralPath $tempBak -Force } } catch { }
    try {
        $null = Write-BackupStatus -Path $StatusFile -Ok $false -Message $reason -Now (Get-Date) -OffsiteConfigured ([bool]$OffsiteFolder) -KeepDays $KeepDays `
            -DurationSeconds ([int]((Get-Date) - $started).TotalSeconds)
    } catch { Write-Log "Could not write the status file: $($_.Exception.Message)" 'WARN' }
}
finally {
    Remove-Item -LiteralPath $lockFile -Force -ErrorAction SilentlyContinue
}
exit $exit
