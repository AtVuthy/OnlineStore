<#
  Helper functions for the OnlineStore backup and restore scripts.
  Nothing here talks to SQL Server or IIS, so it can be tested anywhere (see Test-BackupLib.ps1).
  Works in Windows PowerShell 5.1 (the one on Windows Server) and in PowerShell 7.
#>
Set-StrictMode -Version 2.0

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$script:SetNamePattern = '^\d{4}-\d{2}-\d{2}_\d{6}$'

# ----------------------------------------------------------------------------- SQL Server address

function Get-SqlTarget {
    <# Server and database name from the app's connection string (Server=...;Database=...). The password is never read. #>
    param([Parameter(Mandatory)][string]$ConnectionString)
    $pairs = @{}
    foreach ($part in ($ConnectionString -split ';')) {
        $i = $part.IndexOf('=')
        if ($i -gt 0) { $pairs[$part.Substring(0, $i).Trim().ToLowerInvariant()] = $part.Substring($i + 1).Trim() }
    }
    $server = $null; $database = $null
    foreach ($k in 'server', 'data source', 'address', 'addr', 'network address') { if ($pairs.ContainsKey($k)) { $server = $pairs[$k]; break } }
    foreach ($k in 'database', 'initial catalog') { if ($pairs.ContainsKey($k)) { $database = $pairs[$k]; break } }
    if ([string]::IsNullOrWhiteSpace($server) -or [string]::IsNullOrWhiteSpace($database)) {
        throw "The connection string has no Server and Database. Check ConnectionStrings:DefaultConnection in appsettings.Production.json."
    }
    [pscustomobject]@{ Server = $server; Database = $database }
}

function Test-LocalSqlServer {
    <# True when the Server value points at this computer (a backup file written by SQL Server is then on this computer too). #>
    param([Parameter(Mandatory)][string]$Server)
    $s = $Server.Trim()
    if ($s -match '^(tcp|np|lpc):') { $s = $s.Substring($s.IndexOf(':') + 1) }
    $s = ($s -split '[\\,]')[0].Trim().TrimStart('\')
    if ($s -in '.', '(local)', 'localhost', '127.0.0.1', '::1', '[::1]') { return $true }
    $me = [System.Environment]::MachineName
    return ($s -ieq $me) -or ($s -like "$me.*")
}

function Get-AppSqlUser {
    <# The database user the web site logs in as: "User Id=..." in the connection string, or the IIS application pool when it uses Windows login. #>
    param([Parameter(Mandatory)][string]$ConnectionString, [string]$AppPool = 'OnlineStore')
    foreach ($part in ($ConnectionString -split ';')) {
        $i = $part.IndexOf('=')
        if ($i -gt 0 -and $part.Substring(0, $i).Trim().ToLowerInvariant() -in 'user id', 'uid', 'user') { return $part.Substring($i + 1).Trim() }
    }
    "IIS APPPOOL\$AppPool"
}

# ----------------------------------------------------------------------------- backup sets

function New-BackupSetName {
    param([datetime]$Now = (Get-Date))
    $Now.ToString('yyyy-MM-dd_HHmmss', [System.Globalization.CultureInfo]::InvariantCulture)
}

function Get-SetDate {
    param([Parameter(Mandatory)][string]$Name)
    [datetime]::ParseExact($Name, 'yyyy-MM-dd_HHmmss', [System.Globalization.CultureInfo]::InvariantCulture)
}

function Get-BackupSets {
    <# The backup sets (one folder per run) in a folder, newest first. A set is Complete only when its manifest.json (written last) exists. #>
    param([Parameter(Mandatory)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return @() }
    $found = [System.Collections.Generic.List[object]]::new()
    foreach ($dir in (Get-ChildItem -LiteralPath $Path -Directory -ErrorAction SilentlyContinue)) {
        if ($dir.Name -notmatch $script:SetNamePattern) { continue }
        $manifest = Join-Path $dir.FullName 'manifest.json'
        $complete = $false
        if (Test-Path -LiteralPath $manifest) {
            try { $null = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json; $complete = $true } catch { $complete = $false }
        }
        $bytes = [long]0
        foreach ($f in (Get-ChildItem -LiteralPath $dir.FullName -File -ErrorAction SilentlyContinue)) { $bytes += $f.Length }
        $found.Add([pscustomobject]@{ Name = $dir.Name; Path = $dir.FullName; Created = (Get-SetDate $dir.Name); Complete = $complete; Bytes = $bytes })
    }
    # Always a list, even when it is empty ("@($null | Sort-Object)" would give a list with one empty item).
    @($found | Sort-Object -Property Created -Descending)
}

function Get-SetsToDelete {
    <#
      Which sets to remove. Pure: it only decides, it deletes nothing.
        - complete sets older than KeepDays, but the newest KeepMin complete sets are always kept (a backup is never the last one standing),
        - incomplete sets (a run that failed half way) once they are more than a day old, so a run in progress is left alone.
    #>
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Sets,
        [Parameter(Mandatory)][datetime]$Now,
        [int]$KeepDays = 14,
        [int]$KeepMin = 3
    )
    $delete = @()
    $complete = @($Sets | Where-Object { $_.Complete } | Sort-Object -Property Created -Descending)
    for ($i = 0; $i -lt $complete.Count; $i++) {
        if ($i -ge $KeepMin -and $complete[$i].Created -lt $Now.AddDays(-$KeepDays)) { $delete += $complete[$i] }
    }
    foreach ($s in ($Sets | Where-Object { -not $_.Complete })) {
        if ($s.Created -lt $Now.AddDays(-1)) { $delete += $s }
    }
    $delete
}

function Remove-OldBackupSets {
    param([Parameter(Mandatory)][string]$Path, [datetime]$Now = (Get-Date), [int]$KeepDays = 14, [int]$KeepMin = 3)
    $removed = @()
    foreach ($s in @(Get-SetsToDelete -Sets @(Get-BackupSets -Path $Path) -Now $Now -KeepDays $KeepDays -KeepMin $KeepMin)) {
        # Only ever delete a folder that is directly inside the backup folder and named like a set.
        if ((Split-Path -Parent $s.Path) -ne (Resolve-Path -LiteralPath $Path).Path -or $s.Name -notmatch $script:SetNamePattern) { continue }
        Remove-Item -LiteralPath $s.Path -Recurse -Force
        $removed += $s.Name
    }
    $removed
}

# ----------------------------------------------------------------------------- the files archive

function New-FilesArchive {
    <#
      Zips the things that are not in the database: App_Data (encryption keys, voice messages, return photos, driver ID photos),
      wwwroot\uploads (product photos) and appsettings.Production.json. Entry names use "/" so the ZIP opens everywhere
      (Compress-Archive in Windows PowerShell 5.1 writes "\" and stops at 2 GB; this does neither).
      A file that is locked or unreadable is skipped and listed, it does not stop the backup.
    #>
    param([Parameter(Mandatory)][string]$InstallPath, [Parameter(Mandatory)][string]$ArchivePath)
    $root = (Resolve-Path -LiteralPath $InstallPath).Path.TrimEnd('\', '/')
    $items = [System.Collections.Generic.List[string]]::new()
    foreach ($rel in 'App_Data', 'wwwroot/uploads') {
        $dir = Join-Path $root $rel
        if (Test-Path -LiteralPath $dir) {
            foreach ($f in (Get-ChildItem -LiteralPath $dir -Recurse -File -Force -ErrorAction SilentlyContinue)) {
                $inner = $f.FullName.Substring($root.Length).TrimStart('\', '/') -replace '\\', '/'
                if ($inner -like 'App_Data/sms/*') { continue }          # messages written by the development SMS simulator
                $items.Add($f.FullName)
            }
        }
    }
    $settings = Join-Path $root 'appsettings.Production.json'
    if (Test-Path -LiteralPath $settings) { $items.Add($settings) }

    $skipped = [System.Collections.Generic.List[string]]::new()
    $count = 0
    if (Test-Path -LiteralPath $ArchivePath) { Remove-Item -LiteralPath $ArchivePath -Force }
    $zip = [System.IO.Compression.ZipFile]::Open($ArchivePath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($path in $items) {
            $name = $path.Substring($root.Length).TrimStart('\', '/') -replace '\\', '/'
            try {
                $in = [System.IO.File]::Open($path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
                try {
                    $entry = $zip.CreateEntry($name, [System.IO.Compression.CompressionLevel]::Optimal)
                    $out = $entry.Open()
                    try { $in.CopyTo($out) } finally { $out.Dispose() }
                    $count++
                } finally { $in.Dispose() }
            } catch {
                $skipped.Add($name)
            }
        }
    } finally { $zip.Dispose() }
    [pscustomobject]@{ Path = $ArchivePath; FileCount = $count; Skipped = @($skipped); Bytes = (Get-Item -LiteralPath $ArchivePath).Length }
}

function Expand-FilesArchive {
    <#
      Puts the files of an archive back under InstallPath. appsettings.Production.json (it holds passwords) is only restored with
      -IncludeSettings. A name that would land outside InstallPath (a "..\" trick in a damaged or hostile ZIP) is refused.
    #>
    param([Parameter(Mandatory)][string]$ArchivePath, [Parameter(Mandatory)][string]$InstallPath, [switch]$IncludeSettings)
    $root = [System.IO.Path]::GetFullPath($InstallPath).TrimEnd('\', '/')
    $zip = [System.IO.Compression.ZipFile]::OpenRead($ArchivePath)
    $restored = 0; $refused = @()
    try {
        foreach ($entry in $zip.Entries) {
            if ($entry.FullName.EndsWith('/')) { continue }
            if (-not $IncludeSettings -and $entry.FullName -eq 'appsettings.Production.json') { continue }
            $target = [System.IO.Path]::GetFullPath((Join-Path $root $entry.FullName))
            $inside = $target.StartsWith($root + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)
            if (-not $inside) { $refused += $entry.FullName; continue }
            $dir = Split-Path -Parent $target
            if (-not (Test-Path -LiteralPath $dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target, $true)
            $restored++
        }
    } finally { $zip.Dispose() }
    [pscustomobject]@{ Restored = $restored; Refused = $refused }
}

# ----------------------------------------------------------------------------- checks, manifest, status

function Get-FileSha256 {
    param([Parameter(Mandatory)][string]$Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::OpenRead($Path)
    try { ([System.BitConverter]::ToString($sha.ComputeHash($stream)) -replace '-', '').ToLowerInvariant() }
    finally { $stream.Dispose(); $sha.Dispose() }
}

function Write-JsonFileAtomic {
    <# Writes to a temporary file and renames it, so a reader (the web site, an uptime check) never sees half a file. #>
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)]$Object)
    $dir = Split-Path -Parent $Path
    if ($dir -and -not (Test-Path -LiteralPath $dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
    $tmp = "$Path.tmp"
    $json = $Object | ConvertTo-Json -Depth 6
    [System.IO.File]::WriteAllText($tmp, $json, (New-Object System.Text.UTF8Encoding($false)))
    Move-Item -LiteralPath $tmp -Destination $Path -Force
}

function Read-BackupStatus {
    param([Parameter(Mandatory)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    try { Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json } catch { $null }
}

function Write-BackupStatus {
    <#
      The small report the web site reads (Admin dashboard, /health, e-mail when a backup is overdue).
      A failed run keeps the time of the last SUCCESSFUL backup, so "how old is my newest good backup" stays true.
    #>
    param(
        [Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][bool]$Ok, [Parameter(Mandatory)][string]$Message,
        [datetime]$Now = (Get-Date), [string]$Set = '', [long]$DatabaseBytes = 0, [long]$FilesBytes = 0, [bool]$Verified = $false,
        [bool]$OffsiteConfigured = $false, [bool]$OffsiteOk = $false, [int]$DurationSeconds = 0, [int]$Sets = 0, [int]$KeepDays = 14
    )
    $previous = Read-BackupStatus -Path $Path
    $lastSuccess = $null
    if ($Ok) { $lastSuccess = $Now.ToUniversalTime().ToString('o') }
    elseif ($previous -and ($previous.PSObject.Properties.Name -contains 'lastSuccessUtc') -and $previous.lastSuccessUtc) {
        # PowerShell 7 turns ISO text into a date when reading JSON, 5.1 leaves text: accept both and write ISO UTC text again.
        $lastSuccess = ([datetime]$previous.lastSuccessUtc).ToUniversalTime().ToString('o')
    }
    $status = [ordered]@{
        schema = 1
        lastRunUtc = $Now.ToUniversalTime().ToString('o')
        ok = $Ok
        message = $Message
        lastSuccessUtc = $lastSuccess
        set = $Set
        databaseBytes = $DatabaseBytes
        filesBytes = $FilesBytes
        verified = $Verified
        offsiteConfigured = $OffsiteConfigured
        offsiteOk = $OffsiteOk
        durationSeconds = $DurationSeconds
        sets = $Sets
        keepDays = $KeepDays
        host = [System.Environment]::MachineName
    }
    Write-JsonFileAtomic -Path $Path -Object $status
    $status
}

# ----------------------------------------------------------------------------- copies and warnings

function Copy-BackupSetOffsite {
    <# Copies a finished set to another place (another disk, a network share, a folder that syncs to the cloud) and checks the checksums there. #>
    param([Parameter(Mandatory)][string]$SetPath, [Parameter(Mandatory)][string]$OffsiteFolder)
    if (-not (Test-Path -LiteralPath $OffsiteFolder)) { $null = New-Item -ItemType Directory -Path $OffsiteFolder -Force }
    $name = Split-Path -Leaf $SetPath
    $target = Join-Path $OffsiteFolder $name
    Copy-Item -LiteralPath $SetPath -Destination $target -Recurse -Force
    $manifest = Get-Content -LiteralPath (Join-Path $target 'manifest.json') -Raw | ConvertFrom-Json
    foreach ($f in $manifest.files) {
        $copy = Join-Path $target $f.name
        if (-not (Test-Path -LiteralPath $copy)) { throw "The copy is missing $($f.name)." }
        if ((Get-FileSha256 -Path $copy) -ne $f.sha256) { throw "The copy of $($f.name) is damaged (checksum differs)." }
    }
    $target
}

function Test-SameDrive {
    param([Parameter(Mandatory)][string]$A, [Parameter(Mandatory)][string]$B)
    $ra = [System.IO.Path]::GetPathRoot([System.IO.Path]::GetFullPath($A))
    $rb = [System.IO.Path]::GetPathRoot([System.IO.Path]::GetFullPath($B))
    $ra -ieq $rb
}

function Format-Bytes {
    param([long]$Bytes)
    if ($Bytes -ge 1GB) { return ('{0:N1} GB' -f ($Bytes / 1GB)) }
    if ($Bytes -ge 1MB) { return ('{0:N1} MB' -f ($Bytes / 1MB)) }
    if ($Bytes -ge 1KB) { return ('{0:N0} KB' -f ($Bytes / 1KB)) }
    "$Bytes bytes"
}
