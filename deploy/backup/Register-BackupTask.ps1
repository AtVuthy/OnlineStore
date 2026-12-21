<#
.SYNOPSIS
  Makes Windows run Backup-OnlineStore.ps1 every night, then runs it once and reports whether it worked.

.DESCRIPTION
  Run this once, as Administrator. The task runs as NT AUTHORITY\SYSTEM by default. That account needs the right to back up the database:
  if the first run says "permission denied", run (in SSMS, as an administrator):
      CREATE LOGIN [NT AUTHORITY\SYSTEM] FROM WINDOWS;
      USE [OnlineStoreDB]; CREATE USER [NT AUTHORITY\SYSTEM] FOR LOGIN [NT AUTHORITY\SYSTEM]; ALTER ROLE db_backupoperator ADD MEMBER [NT AUTHORITY\SYSTEM];
  (The web site's own login must NOT get this right. It does not need it.)

.EXAMPLE
  .\Register-BackupTask.ps1 -BackupPath D:\Backup\OnlineStore -OffsiteFolder \\nas\backups\onlinestore -At 02:30
#>
[CmdletBinding()]
param(
    [string]$InstallPath = 'C:\inetpub\OnlineStore',
    [string]$BackupPath = 'D:\Backup\OnlineStore',
    [string]$OffsiteFolder = '',
    [string]$At = '02:30',
    [int]$KeepDays = 14,
    [string]$TaskName = 'OnlineStore Backup',
    [string]$ScriptsPath = (Join-Path $env:ProgramData 'OnlineStore\Backup'),
    [switch]$SkipTestRun
)
$ErrorActionPreference = 'Stop'
$statusFile = Join-Path (Join-Path $InstallPath 'App_Data') 'backup-status.json'
if (-not (Test-Path -LiteralPath $InstallPath)) { throw "Cannot find $InstallPath. Is -InstallPath right?" }
if (-not (Test-Path -LiteralPath $BackupPath)) { $null = New-Item -ItemType Directory -Path $BackupPath -Force }

# The task runs as SYSTEM, so the scripts it runs must not be changeable by ordinary users. They are copied to a private folder
# (the folder you downloaded them to may be deleted or edited later) and that folder is limited to Administrators and SYSTEM.
$null = New-Item -ItemType Directory -Path $ScriptsPath -Force
foreach ($f in 'BackupLib.ps1', 'SqlBackup.ps1', 'Backup-OnlineStore.ps1', 'Restore-OnlineStore.ps1') { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $f) -Destination $ScriptsPath -Force }
& icacls.exe $ScriptsPath /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' | Out-Null
$script = Join-Path $ScriptsPath 'Backup-OnlineStore.ps1'
Write-Host "The scripts were copied to $ScriptsPath (to restore later, run $ScriptsPath\Restore-OnlineStore.ps1). Run this script again after updating the site to refresh them."

# The backup folder holds personal data and passwords: only administrators and the system may read it.
try {
    & icacls.exe $BackupPath /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' | Out-Null
    Write-Host "Only Administrators and SYSTEM can open $BackupPath now."
} catch { Write-Warning "Could not restrict access to $BackupPath. Please make it private yourself." }

$argument = '-NoProfile -ExecutionPolicy Bypass -File "{0}" -InstallPath "{1}" -BackupPath "{2}" -KeepDays {3}' -f $script, $InstallPath, $BackupPath, $KeepDays
if ($OffsiteFolder) { $argument += ' -OffsiteFolder "{0}"' -f $OffsiteFolder }
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument $argument
$trigger = New-ScheduledTaskTrigger -Daily -At $At
$principal = New-ScheduledTaskPrincipal -UserId 'NT AUTHORITY\SYSTEM' -LogonType ServiceAccount -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Hours 4)
$null = Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force
Write-Host "Task '$TaskName' will run every day at $At as SYSTEM." -ForegroundColor Green

if ($SkipTestRun) { return }
Write-Host 'Running it once now to check that it works (this can take a few minutes) ...'
$before = Get-Date
Start-ScheduledTask -TaskName $TaskName
$status = $null
for ($i = 0; $i -lt 120; $i++) {                      # up to 20 minutes
    Start-Sleep -Seconds 10
    if (Test-Path -LiteralPath $statusFile) {
        $s = Get-Content -LiteralPath $statusFile -Raw | ConvertFrom-Json
        if ([datetime]$s.lastRunUtc -gt $before.ToUniversalTime().AddSeconds(-5)) { $status = $s; break }
    }
    if ((Get-ScheduledTask -TaskName $TaskName).State -ne 'Running' -and $i -gt 3 -and -not $status) { Start-Sleep -Seconds 5 }
}
if ($status -and $status.ok) {
    Write-Host ("It works. Backup {0}: database {1:N1} MB, files {2:N1} MB. {3}" -f $status.set, ($status.databaseBytes / 1MB), ($status.filesBytes / 1MB), $status.message) -ForegroundColor Green
    if (-not $OffsiteFolder) { Write-Warning 'There is no -OffsiteFolder yet. A backup on the same computer does not protect you from a stolen or broken server. Run this script again with -OffsiteFolder.' }
} elseif ($status) {
    Write-Host "The test backup FAILED: $($status.message)" -ForegroundColor Red
    Write-Host "See $BackupPath\backup.log. If it says permission denied, give SYSTEM the right to back up (see the top of this script)."
    exit 1
} else {
    Write-Host "No answer from the test run yet. Look at $BackupPath\backup.log and the task in Task Scheduler." -ForegroundColor Yellow
    exit 1
}
