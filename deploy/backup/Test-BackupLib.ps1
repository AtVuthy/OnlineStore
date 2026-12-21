<#
  Tests for the backup and restore scripts. Run:   pwsh -File deploy/backup/Test-BackupLib.ps1     (or powershell.exe on Windows)
  Everything except SQL Server itself is real: the scripts run as separate processes against temporary folders, with a stand-in
  (FakeSql.ps1 below) that writes a small file where SQL Server would write the .bak. Exit code 0 = all passed.
#>
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'BackupLib.ps1')

$script:passed = 0; $script:failed = 0
function Assert-That { param([bool]$Condition, [string]$Name)
    if ($Condition) { $script:passed++; Write-Host "PASS $Name" } else { $script:failed++; Write-Host "FAIL $Name" -ForegroundColor Red } }
function Assert-Equal { param($Actual, $Expected, [string]$Name)
    if ($Actual -is [array] -or $Expected -is [array]) { $ok = ((@($Actual) -join '|') -eq (@($Expected) -join '|')) } else { $ok = ($Actual -eq $Expected) }
    if ($ok) { $script:passed++; Write-Host "PASS $Name" } else { $script:failed++; Write-Host "FAIL $Name  (got '$Actual', expected '$Expected')" -ForegroundColor Red } }
function Assert-Throws { param([scriptblock]$Code, [string]$Name, [string]$Like = '*')
    try { & $Code; $script:failed++; Write-Host "FAIL $Name (no error)" -ForegroundColor Red }
    catch { if ($_.Exception.Message -like $Like) { $script:passed++; Write-Host "PASS $Name" } else { $script:failed++; Write-Host "FAIL $Name (wrong error: $($_.Exception.Message))" -ForegroundColor Red } } }

$work = Join-Path ([System.IO.Path]::GetTempPath()) ('os-backup-test-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work
# The PowerShell to start the scripts with: the one running this test (powershell.exe on Windows Server; pwsh elsewhere).
$pwsh = (Get-Process -Id $PID).Path
if ((Split-Path -Leaf $pwsh) -notmatch '^(pwsh|powershell)(\.exe)?$') {          # started through the dotnet host: use the pwsh command
    $cmd = Get-Command pwsh -ErrorAction SilentlyContinue
    if ($cmd) { $pwsh = $cmd.Source } else { throw 'Cannot find pwsh to start the scripts with.' }
}

function New-FakeSite {
    param([string]$Name)
    $site = Join-Path $work $Name
    foreach ($d in 'App_Data/keys', 'App_Data/voice', 'App_Data/returns', 'App_Data/driver-documents', 'App_Data/sms', 'wwwroot/uploads/products', 'wwwroot/css') {
        $null = New-Item -ItemType Directory -Path (Join-Path $site $d) -Force
    }
    Set-Content -Path (Join-Path $site 'App_Data/keys/key-1.xml') -Value '<key>secret-key-material</key>'
    Set-Content -Path (Join-Path $site 'App_Data/voice/v1.webm') -Value 'voice-bytes'
    Set-Content -Path (Join-Path $site 'App_Data/returns/p1.jpg') -Value 'photo-bytes'
    Set-Content -Path (Join-Path $site 'App_Data/driver-documents/id1.jpg') -Value 'id-photo-bytes'
    Set-Content -Path (Join-Path $site 'App_Data/sms/message.txt') -Value 'simulated sms'
    Set-Content -Path (Join-Path $site 'wwwroot/uploads/products/a.jpg') -Value 'product-photo'
    Set-Content -Path (Join-Path $site 'wwwroot/css/site.css') -Value 'not part of the backup'
    Set-Content -Path (Join-Path $site 'appsettings.Production.json') -Value '{ "ConnectionStrings": { "DefaultConnection": "Server=localhost;Database=OnlineStoreDB;User Id=onlinestore;Password=Pa;ss=1;TrustServerCertificate=True" } }'
    $site
}

# The stand-in for SQL Server: the same functions as SqlBackup.ps1, controlled with environment variables (the scripts run as child processes).
$fakeSql = Join-Path $work 'FakeSql.ps1'
Set-Content -Path $fakeSql -Value @'
function New-BackupSqlContext { param($Target, $ConnectionString = '') [pscustomobject]@{ Server = $Target.Server; Database = $Target.Database } }
function Get-SqlBackupFolder { param($Context) if ($env:FAKE_SQL_FOLDER) { $env:FAKE_SQL_FOLDER } else { $null } }
function Invoke-SqlBackup { param($Context, $Path, $Label)
    if ($env:FAKE_SQL_FAIL) { throw $env:FAKE_SQL_FAIL }
    [System.IO.File]::WriteAllText($Path, ('FAKE-DATABASE ' + $Context.Database + ' ' + $env:FAKE_SQL_CONTENT)); $true }
function Invoke-SqlVerify { param($Context, $Path) if ($env:FAKE_SQL_VERIFY_FAIL) { throw 'the backup is damaged' } }
function Invoke-SqlRestore { param($Context, $Path) Add-Content -Path $env:FAKE_SQL_LOG -Value ('RESTORE ' + $Context.Database + ' from ' + (Split-Path -Leaf $Path) + ' content=' + (Get-Content -LiteralPath $Path -Raw)) }
function Repair-SqlAppUser { param($Context, $UserName) Add-Content -Path $env:FAKE_SQL_LOG -Value ('REPAIR-USER ' + $UserName); if ($env:FAKE_SQL_REPAIR_FAIL) { throw 'no such login' } }
'@

function Invoke-Backup {
    param([string]$Site, [string]$Backups, [string[]]$Extra = @())
    & $pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Backup-OnlineStore.ps1') -InstallPath $Site -BackupPath $Backups -SqlProvider $fakeSql @Extra *> $null
    $LASTEXITCODE
}

try {
    # ---------------------------------------------------------------- connection string and server
    $t = Get-SqlTarget 'Server=localhost\SQLEXPRESS;Database=OnlineStoreDB;User Id=onlinestore;Password=secret;'
    Assert-Equal $t.Server 'localhost\SQLEXPRESS' 'target: server'
    Assert-Equal $t.Database 'OnlineStoreDB' 'target: database'
    $t = Get-SqlTarget 'Data Source=db01;Initial Catalog=Shop;Integrated Security=True'
    Assert-Equal ($t.Server + '/' + $t.Database) 'db01/Shop' 'target: Data Source and Initial Catalog spellings'
    Assert-That (-not ($t.PSObject.Properties.Name -contains 'Password')) 'target: the password is never read'
    Assert-Throws { Get-SqlTarget 'User Id=a;Password=b' } 'target: no server or database is an error' '*Server and Database*'
    foreach ($s in '.', '(local)', 'localhost', 'localhost\SQLEXPRESS', 'tcp:localhost,1433', '127.0.0.1', [System.Environment]::MachineName) { Assert-That (Test-LocalSqlServer $s) "local server: $s" }
    foreach ($s in 'db01.example.com', '10.0.0.5', 'sql.mycompany.local\PROD') { Assert-That (-not (Test-LocalSqlServer $s)) "remote server: $s" }

    Assert-Equal (Get-AppSqlUser 'Server=.;Database=D;User Id=onlinestore;Password=x') 'onlinestore' 'app user: SQL login from the connection string'
    Assert-Equal (Get-AppSqlUser 'Server=.;Database=D;uid=shopuser;pwd=x') 'shopuser' 'app user: the uid spelling'
    Assert-Equal (Get-AppSqlUser 'Server=.;Database=D;Integrated Security=True' -AppPool 'MyPool') 'IIS APPPOOL\MyPool' 'app user: Windows login means the application pool'

    # ---------------------------------------------------------------- which sets to remove
    $now = [datetime]'2026-12-22T03:00:00'
    function New-Set { param([int]$DaysAgo, [bool]$Complete = $true, [int]$HoursAgo = 0)
        $d = $now.AddDays(-$DaysAgo).AddHours(-$HoursAgo)
        [pscustomobject]@{ Name = (New-BackupSetName -Now $d); Path = 'x'; Created = $d; Complete = $Complete; Bytes = 1 } }
    $sets = 0..9 | ForEach-Object { New-Set -DaysAgo $_ }
    $del = @(Get-SetsToDelete -Sets $sets -Now $now -KeepDays 7 -KeepMin 3)
    Assert-Equal $del.Count 2 'rotation: 10 daily sets, keep 7 days -> the 2 older than a week go (days 8 and 9)'
    Assert-That (-not ($del | Where-Object { $_.Created -ge $now.AddDays(-7) })) 'rotation: nothing newer than KeepDays is removed'
    $old = @(30, 40, 50, 60 | ForEach-Object { New-Set -DaysAgo $_ })
    $del = @(Get-SetsToDelete -Sets $old -Now $now -KeepDays 14 -KeepMin 3)
    Assert-Equal $del.Count 1 'rotation: when every set is old, the newest 3 are still kept (only the oldest goes)'
    Assert-Equal $del[0].Created $now.AddDays(-60) 'rotation: ... and it is the oldest one'
    Assert-Equal @(Get-SetsToDelete -Sets @((New-Set -DaysAgo 90)) -Now $now -KeepDays 14 -KeepMin 3).Count 0 'rotation: the last backup standing is never removed'
    $mixed = @((New-Set -DaysAgo 0 -Complete $false -HoursAgo 1), (New-Set -DaysAgo 3 -Complete $false), (New-Set -DaysAgo 1), (New-Set -DaysAgo 2))
    $del = @(Get-SetsToDelete -Sets $mixed -Now $now -KeepDays 14 -KeepMin 3)
    Assert-Equal $del.Count 1 'rotation: a failed run older than a day is removed, one that may still be running is left'
    Assert-That (-not $del[0].Complete) 'rotation: ... and it is the incomplete one'
    Assert-Equal @(Get-SetsToDelete -Sets @() -Now $now).Count 0 'rotation: no sets, nothing to do'

    # ---------------------------------------------------------------- sets on disk
    $folder = Join-Path $work 'sets'
    $null = New-Item -ItemType Directory -Path $folder
    foreach ($n in '2026-12-01_020000', '2026-12-02_020000', '2026-12-03_020000', '2026-12-04_020000') {
        $d = New-Item -ItemType Directory -Path (Join-Path $folder $n); Set-Content (Join-Path $d.FullName 'database.bak') 'x'
        if ($n -ne '2026-12-02_020000') { Set-Content (Join-Path $d.FullName 'manifest.json') '{ "schema": 1, "files": [] }' }
    }
    Set-Content (Join-Path $folder '2026-12-05_020000') 'a file, not a folder'
    $null = New-Item -ItemType Directory -Path (Join-Path $folder 'my-notes')
    $found = @(Get-BackupSets -Path $folder)
    Assert-Equal $found.Count 4 'sets: only folders named like a set count'
    Assert-Equal $found[0].Name '2026-12-04_020000' 'sets: newest first'
    Assert-That ((($found | Where-Object Name -eq '2026-12-02_020000').Complete) -eq $false) 'sets: no manifest.json = not complete'
    Assert-That ((($found | Where-Object Name -eq '2026-12-03_020000').Bytes) -gt 0) 'sets: size is counted'
    $emptyDir = Join-Path $work 'empty-backups'; $null = New-Item -ItemType Directory -Path $emptyDir
    Assert-Equal @(Get-BackupSets -Path $emptyDir).Count 0 'sets: an empty backup folder (the very first run) has no sets, not one empty one'
    Assert-Equal @(Get-BackupSets -Path (Join-Path $work 'no-such-folder')).Count 0 'sets: a folder that does not exist has no sets'
    Assert-Equal @(Remove-OldBackupSets -Path $emptyDir).Count 0 'cleanup: nothing to remove returns an empty list'
    $removed = @(Remove-OldBackupSets -Path $folder -Now ([datetime]'2026-12-22') -KeepDays 14 -KeepMin 1)
    Assert-Equal ($removed | Sort-Object) @('2026-12-01_020000', '2026-12-02_020000', '2026-12-03_020000') 'cleanup: removes old and failed sets'
    Assert-That (Test-Path (Join-Path $folder '2026-12-04_020000')) 'cleanup: keeps the newest complete set'
    Assert-That (Test-Path (Join-Path $folder 'my-notes')) 'cleanup: never touches a folder that is not a backup set'

    # ---------------------------------------------------------------- the files archive
    $site = New-FakeSite 'site1'
    $zipPath = Join-Path $work 'files1.zip'
    $a = New-FilesArchive -InstallPath $site -ArchivePath $zipPath
    $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    $names = @($zip.Entries | ForEach-Object { $_.FullName } | Sort-Object)
    $zip.Dispose()
    Assert-Equal $a.FileCount 6 'archive: the 6 files that matter'
    Assert-That ($names -contains 'App_Data/keys/key-1.xml') 'archive: the encryption keys are in it'
    Assert-That ($names -contains 'App_Data/driver-documents/id1.jpg') 'archive: drivers'' ID photos are in it'
    Assert-That ($names -contains 'wwwroot/uploads/products/a.jpg') 'archive: product photos are in it'
    Assert-That ($names -contains 'appsettings.Production.json') 'archive: the settings file is in it'
    Assert-That (-not ($names | Where-Object { $_ -like 'App_Data/sms/*' })) 'archive: the SMS simulator folder is left out'
    Assert-That (-not ($names | Where-Object { $_ -like 'wwwroot/css/*' })) 'archive: files that ship with the app are left out'
    Assert-That (-not ($names | Where-Object { $_ -match '\\' })) 'archive: entry names use / (opens everywhere)'
    $empty = Join-Path $work 'emptysite'; $null = New-Item -ItemType Directory -Path $empty
    Assert-Equal (New-FilesArchive -InstallPath $empty -ArchivePath (Join-Path $work 'e.zip')).FileCount 0 'archive: a site with none of these folders still gives a valid archive'

    # ---------------------------------------------------------------- restoring files
    $site2 = Join-Path $work 'site2'; $null = New-Item -ItemType Directory -Path $site2
    Set-Content (Join-Path $site2 'appsettings.Production.json') 'CURRENT-SETTINGS'
    $r = Expand-FilesArchive -ArchivePath $zipPath -InstallPath $site2
    Assert-Equal $r.Restored 5 'restore: 5 files without the settings'
    Assert-Equal (Get-Content (Join-Path $site2 'App_Data/keys/key-1.xml') -Raw).Trim() '<key>secret-key-material</key>' 'restore: file contents are back'
    Assert-Equal (Get-Content (Join-Path $site2 'appsettings.Production.json') -Raw).Trim() 'CURRENT-SETTINGS' 'restore: the current settings are NOT overwritten by default'
    $r = Expand-FilesArchive -ArchivePath $zipPath -InstallPath $site2 -IncludeSettings
    Assert-That ((Get-Content (Join-Path $site2 'appsettings.Production.json') -Raw) -like '*ConnectionStrings*') 'restore: -IncludeSettings brings the settings back'
    $evil = Join-Path $work 'evil.zip'
    $z = [System.IO.Compression.ZipFile]::Open($evil, 'Create')
    foreach ($n in '../outside-1.txt', '..\..\outside-2.txt', 'App_Data/ok.txt') { $e = $z.CreateEntry($n); $w = New-Object System.IO.StreamWriter($e.Open()); $w.Write('x'); $w.Dispose() }
    $z.Dispose()
    $site3 = Join-Path $work 'deep/site3'; $null = New-Item -ItemType Directory -Path $site3 -Force
    $r = Expand-FilesArchive -ArchivePath $evil -InstallPath $site3
    Assert-Equal $r.Restored 1 'restore: a ZIP with ../ names - only the safe file is written'
    Assert-That (-not (Test-Path (Join-Path $work 'deep/outside-1.txt'))) 'restore: nothing is written outside the site folder (zip slip)'
    Assert-That ($r.Refused.Count -ge 1) 'restore: the refused names are reported'

    # ---------------------------------------------------------------- the status file the web site reads
    $statusFile = Join-Path $work 'status/backup-status.json'
    Assert-That ($null -eq (Read-BackupStatus -Path $statusFile)) 'status: no file = null'
    $s1 = Write-BackupStatus -Path $statusFile -Ok $true -Message 'OK' -Now ([datetime]'2026-12-20T02:30:00Z') -Set '2026-12-20_023000' -DatabaseBytes 100 -FilesBytes 50
    $read = Read-BackupStatus -Path $statusFile
    Assert-That ($read.ok -eq $true -and $read.set -eq '2026-12-20_023000' -and $read.databaseBytes -eq 100) 'status: a good run is written'
    Assert-That ([datetime]$read.lastSuccessUtc -eq [datetime]'2026-12-20T02:30:00Z') 'status: a good run sets lastSuccessUtc'
    $null = Write-BackupStatus -Path $statusFile -Ok $false -Message 'disk full' -Now ([datetime]'2026-12-21T02:30:00Z')
    $read = Read-BackupStatus -Path $statusFile
    Assert-That ($read.ok -eq $false -and $read.message -eq 'disk full') 'status: a failed run is written'
    Assert-That ([datetime]$read.lastSuccessUtc -eq [datetime]'2026-12-20T02:30:00Z') 'status: a failed run keeps the time of the last GOOD backup'
    Assert-That (-not (Test-Path "$statusFile.tmp")) 'status: no half-written temporary file is left'
    Set-Content $statusFile '{ this is not json'
    Assert-That ($null -eq (Read-BackupStatus -Path $statusFile)) 'status: a damaged file reads as null, not as an error'

    # ---------------------------------------------------------------- offsite copy
    $set = Join-Path $work 'offsite-src/2026-12-22_023000'; $null = New-Item -ItemType Directory -Path $set -Force
    Set-Content (Join-Path $set 'database.bak') 'database-bytes'
    Write-JsonFileAtomic -Path (Join-Path $set 'manifest.json') -Object ([ordered]@{ files = @([ordered]@{ name = 'database.bak'; bytes = 14; sha256 = (Get-FileSha256 -Path (Join-Path $set 'database.bak')) }) })
    $copy = Copy-BackupSetOffsite -SetPath $set -OffsiteFolder (Join-Path $work 'offsite-dst')
    Assert-That (Test-Path (Join-Path $copy 'database.bak')) 'offsite: the set is copied'
    Write-JsonFileAtomic -Path (Join-Path $set 'manifest.json') -Object ([ordered]@{ files = @([ordered]@{ name = 'database.bak'; bytes = 14; sha256 = ('0' * 64) }) })
    Assert-Throws { Copy-BackupSetOffsite -SetPath $set -OffsiteFolder (Join-Path $work 'offsite-dst2') } 'offsite: a copy whose checksum differs is an error' '*damaged*'
    Assert-That (Test-SameDrive $work $set) 'same drive: two folders on one drive'
    Assert-Equal (Format-Bytes 1536) '2 KB' 'format: KB'
    Assert-Equal (Format-Bytes 3MB) '3.0 MB' 'format: MB'

    # ---------------------------------------------------------------- the backup script, end to end (SQL Server stood in for)
    Remove-Item Env:FAKE_SQL_* -ErrorAction SilentlyContinue
    $env:FAKE_SQL_CONTENT = 'v1'
    $site = New-FakeSite 'e2e'
    $backups = Join-Path $work 'e2e-backups'
    Assert-Equal (Invoke-Backup $site $backups) 0 'backup: a normal run succeeds (exit 0)'
    $sets = @(Get-BackupSets -Path $backups)
    Assert-Equal $sets.Count 1 'backup: one set is made'
    Assert-That ($sets[0].Complete) 'backup: the set is complete (manifest written last)'
    foreach ($f in 'database.bak', 'files.zip', 'manifest.json') { Assert-That (Test-Path (Join-Path $sets[0].Path $f)) "backup: set has $f" }
    $m = Get-Content (Join-Path $sets[0].Path 'manifest.json') -Raw | ConvertFrom-Json
    Assert-That (($m.files | ForEach-Object { (Get-FileSha256 -Path (Join-Path $sets[0].Path $_.name)) -eq $_.sha256 }) -notcontains $false) 'backup: manifest checksums match the files'
    $st = Read-BackupStatus -Path (Join-Path $site 'App_Data/backup-status.json')
    Assert-That ($st.ok -and $st.verified -and $st.sets -eq 1 -and $st.message -like 'OK*') 'backup: status file says OK for the web site'
    Assert-That (-not (Test-Path (Join-Path $backups 'backup.lock'))) 'backup: the lock file is removed'
    Assert-That ((Get-Content (Join-Path $backups 'backup.log') -Raw) -like '*finished*') 'backup: backup.log has the story'

    Start-Sleep -Seconds 1
    Assert-Equal (Invoke-Backup $site $backups) 0 'backup: a second run succeeds'
    Assert-Equal @(Get-BackupSets -Path $backups).Count 2 'backup: a second set is made (the first is kept)'

    # SQL Server writes into its own folder first; the file is then moved into the set
    $sqlFolder = Join-Path $work 'sql-default'; $null = New-Item -ItemType Directory -Path $sqlFolder
    $env:FAKE_SQL_FOLDER = $sqlFolder
    Start-Sleep -Seconds 1
    Assert-Equal (Invoke-Backup $site $backups) 0 'backup: works when SQL Server has its own backup folder'
    Assert-Equal @(Get-ChildItem $sqlFolder -File).Count 0 'backup: ... and nothing is left in SQL Server''s folder'
    Remove-Item Env:FAKE_SQL_FOLDER

    # a failed database backup
    $before = Read-BackupStatus -Path (Join-Path $site 'App_Data/backup-status.json')
    $env:FAKE_SQL_FAIL = 'Cannot open backup device. Operating system error 5 (Access is denied).'
    Start-Sleep -Seconds 1
    Assert-Equal (Invoke-Backup $site $backups) 1 'failure: a failed database backup exits 1'
    $after = Read-BackupStatus -Path (Join-Path $site 'App_Data/backup-status.json')
    Assert-That ($after.ok -eq $false -and $after.message -like '*Access is denied*') 'failure: the status file carries the reason'
    Assert-That ($after.lastSuccessUtc -eq $before.lastSuccessUtc) 'failure: the time of the last good backup is kept'
    Assert-That (@(Get-BackupSets -Path $backups | Where-Object { -not $_.Complete }).Count -eq 0) 'failure: no half-made set is left behind'
    Assert-That (-not (Test-Path (Join-Path $backups 'backup.lock'))) 'failure: the lock file is removed'
    Remove-Item Env:FAKE_SQL_FAIL

    # a backup that does not verify is a failure
    $env:FAKE_SQL_VERIFY_FAIL = '1'
    Start-Sleep -Seconds 1
    Assert-Equal (Invoke-Backup $site $backups) 1 'failure: a backup that fails RESTORE VERIFYONLY exits 1'
    Remove-Item Env:FAKE_SQL_VERIFY_FAIL

    # another backup running
    Set-Content (Join-Path $backups 'backup.lock') 'someone else'
    Assert-Equal (Invoke-Backup $site $backups) 2 'lock: a fresh lock file means another backup runs (exit 2)'
    (Get-Item (Join-Path $backups 'backup.lock')).LastWriteTime = (Get-Date).AddHours(-7)
    Start-Sleep -Seconds 1
    Assert-Equal (Invoke-Backup $site $backups) 0 'lock: a lock older than 6 hours is a crashed run and is taken over'

    # wrong install path
    Assert-Equal (Invoke-Backup (Join-Path $work 'nowhere') (Join-Path $work 'b2')) 1 'failure: a wrong -InstallPath is reported, not ignored'

    # offsite
    $off = Join-Path $work 'e2e-offsite'
    Start-Sleep -Seconds 1
    Assert-Equal (Invoke-Backup $site $backups @('-OffsiteFolder', $off)) 0 'offsite: run with a second place succeeds'
    Assert-Equal @(Get-BackupSets -Path $off).Count 1 'offsite: the set is there'
    Assert-That ((Read-BackupStatus -Path (Join-Path $site 'App_Data/backup-status.json')).offsiteOk) 'offsite: status says the copy worked'
    $blocked = Join-Path $work 'blocked-file'; Set-Content $blocked 'a file, so a folder cannot be made there'
    Start-Sleep -Seconds 1
    Assert-Equal (Invoke-Backup $site $backups @('-OffsiteFolder', (Join-Path $blocked 'inside'))) 0 'offsite: a failed copy does not fail the backup itself'
    $st = Read-BackupStatus -Path (Join-Path $site 'App_Data/backup-status.json')
    Assert-That ($st.ok -and -not $st.offsiteOk -and $st.message -like '*offsite*failed*') 'offsite: ... but the status warns about it'

    # keep days: old sets are removed when a new backup runs
    $old = Join-Path $backups '2020-01-01_020000'
    $null = New-Item -ItemType Directory -Path $old; Set-Content (Join-Path $old 'database.bak') 'old'; Set-Content (Join-Path $old 'manifest.json') '{ "schema": 1, "files": [] }'
    Start-Sleep -Seconds 1
    Assert-Equal (Invoke-Backup $site $backups @('-KeepDays', '14')) 0 'rotation: run with an old set around'
    Assert-That (-not (Test-Path $old)) 'rotation: the set from 2020 was removed'

    # ---------------------------------------------------------------- the restore script, end to end
    $restoreSite = New-FakeSite 'restore-site'
    $restoreBackups = Join-Path $work 'restore-backups'
    $env:FAKE_SQL_CONTENT = 'ORIGINAL'
    Assert-Equal (Invoke-Backup $restoreSite $restoreBackups) 0 'restore setup: make a backup'
    $good = (Get-BackupSets -Path $restoreBackups)[0].Path
    $env:FAKE_SQL_LOG = Join-Path $work 'restore.log'
    Remove-Item $env:FAKE_SQL_LOG -ErrorAction SilentlyContinue
    function Invoke-Restore { param([string]$Set, [string[]]$Extra = @())
        & $pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Restore-OnlineStore.ps1') -BackupSet $Set -InstallPath $restoreSite -BackupPath $restoreBackups -NoIis -SqlProvider $fakeSql @Extra *> $null
        $LASTEXITCODE }
    # disaster: photos lost, a key changed
    Remove-Item (Join-Path $restoreSite 'wwwroot/uploads/products/a.jpg')
    Set-Content (Join-Path $restoreSite 'App_Data/keys/key-1.xml') 'CORRUPTED'
    Set-Content (Join-Path $restoreSite 'appsettings.Production.json') '{ "ConnectionStrings": { "DefaultConnection": "Server=localhost;Database=OnlineStoreDB;User Id=x" }, "Mine": true }'

    Assert-Equal (Invoke-Restore $good @('-ConfirmText', 'nope', '-SkipSafetyBackup')) 3 'restore: without typing RESTORE nothing happens (exit 3)'
    Assert-That (-not (Test-Path $env:FAKE_SQL_LOG)) 'restore: ... the database was not touched'
    Assert-That (-not (Test-Path (Join-Path $restoreSite 'wwwroot/uploads/products/a.jpg'))) 'restore: ... and no file was written'

    $damaged = Join-Path $work 'damaged-set'; Copy-Item $good $damaged -Recurse
    $bytes = [System.IO.File]::ReadAllBytes((Join-Path $damaged 'database.bak')); $bytes[0] = $bytes[0] -bxor 0xFF; [System.IO.File]::WriteAllBytes((Join-Path $damaged 'database.bak'), $bytes)
    Assert-Equal (Invoke-Restore $damaged @('-ConfirmText', 'RESTORE', '-SkipSafetyBackup')) 1 'restore: a damaged backup is refused (checksum)'
    Assert-That (-not (Test-Path $env:FAKE_SQL_LOG)) 'restore: ... before anything was changed'
    Assert-Equal (Invoke-Restore (Join-Path $work 'no-such-set') @('-ConfirmText', 'RESTORE')) 1 'restore: a folder that is not a backup set is refused'

    $setsBefore = @(Get-BackupSets -Path $restoreBackups).Count
    Start-Sleep -Seconds 1
    Assert-Equal (Invoke-Restore $good @('-ConfirmText', 'RESTORE')) 0 'restore: a good set is restored (exit 0)'
    Assert-That ((Get-Content $env:FAKE_SQL_LOG -Raw) -like '*RESTORE OnlineStoreDB*content=FAKE-DATABASE OnlineStoreDB ORIGINAL*') 'restore: the database from the backup was restored'
    Assert-That ((Get-Content $env:FAKE_SQL_LOG -Raw) -like '*REPAIR-USER x*') 'restore: the web site''s database user (from the current settings) is tied to its login again (orphaned user)'
    Assert-That (Test-Path (Join-Path $restoreSite 'wwwroot/uploads/products/a.jpg')) 'restore: the lost photo is back'
    Assert-Equal (Get-Content (Join-Path $restoreSite 'App_Data/keys/key-1.xml') -Raw).Trim() '<key>secret-key-material</key>' 'restore: the corrupted key file is back as it was'
    Assert-That ((Get-Content (Join-Path $restoreSite 'appsettings.Production.json') -Raw) -like '*"Mine": true*') 'restore: the current settings were kept'
    Assert-That (@(Get-BackupSets -Path $restoreBackups).Count -eq $setsBefore + 1) 'restore: a safety backup of the state before the restore was made'

    # a user that cannot be repaired is a warning, not a failed restore
    $env:FAKE_SQL_REPAIR_FAIL = '1'; Remove-Item $env:FAKE_SQL_LOG -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 1
    Assert-Equal (Invoke-Restore $good @('-ConfirmText', 'RESTORE', '-SkipSafetyBackup')) 0 'restore: if the database user cannot be repaired the restore still succeeds (with a warning)'
    Remove-Item Env:FAKE_SQL_REPAIR_FAIL

    # a new server: no settings file yet, -IncludeSettings reads the connection from the backup
    $newServer = Join-Path $work 'new-server'; $null = New-Item -ItemType Directory -Path $newServer
    Remove-Item $env:FAKE_SQL_LOG
    & $pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Restore-OnlineStore.ps1') -BackupSet $good -InstallPath $newServer -BackupPath $restoreBackups -NoIis -IncludeSettings -SkipSafetyBackup -ConfirmText RESTORE -SqlProvider $fakeSql *> $null
    Assert-Equal $LASTEXITCODE 0 'new server: restore with -IncludeSettings works without a settings file'
    Assert-That (Test-Path (Join-Path $newServer 'appsettings.Production.json')) 'new server: the settings came with the backup'
    Assert-That (Test-Path (Join-Path $newServer 'App_Data/keys/key-1.xml')) 'new server: the encryption keys came with the backup (everyone stays logged in)'
}
finally {
    Remove-Item Env:FAKE_SQL_* -ErrorAction SilentlyContinue
    if ($env:BACKUP_TEST_KEEP) { Write-Host "Test folders kept in $work" } else { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Host ''
Write-Host "$script:passed passed, $script:failed failed."
if ($script:failed -gt 0) { exit 1 }
