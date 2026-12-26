<#
.SYNOPSIS
    Run by the uninstaller of OnlineStore-Setup.exe: removes the IIS website and its application pool.
    It does NOT delete your files, photos or database (so you cannot lose your shop by accident).
#>
$ErrorActionPreference = "Continue"
$key = "HKLM:\Software\OnlineStore"
if (-not (Test-Path $key)) { Write-Host "Nothing to remove."; exit 0 }
$name = (Get-ItemProperty $key).SiteName
$path = (Get-ItemProperty $key).InstallPath
try {
    Import-Module WebAdministration
    if (Get-Website -Name $name -ErrorAction SilentlyContinue) { Stop-Website -Name $name -ErrorAction SilentlyContinue; Remove-Website -Name $name; Write-Host "Removed the IIS website '$name'." }
    if (Test-Path "IIS:\AppPools\$name") { Remove-WebAppPool -Name $name; Write-Host "Removed the application pool '$name'." }
    Get-NetFirewallRule -DisplayName "OnlineStore HTTP/HTTPS" -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
} catch { Write-Host "Could not remove everything: $($_.Exception.Message)" }
Remove-Item $key -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "Your files in '$path' and your database were NOT deleted. Delete them yourself if you no longer need them."
exit 0
