<#
  The only part of the backup scripts that talks to SQL Server (through System.Data.SqlClient, which Windows PowerShell 5.1 has built in).
  The other scripts call these functions, so the tests can swap in a stand-in (Test-BackupLib.ps1).
#>
Set-StrictMode -Version 2.0

function ConvertTo-SqlName { param([string]$Name) '[' + $Name.Replace(']', ']]') + ']' }
function ConvertTo-SqlText { param([string]$Text) "N'" + $Text.Replace("'", "''") + "'" }

function New-BackupSqlContext {
    <#
      How to log in to SQL Server for BACKUP and RESTORE. By default: the Windows account that runs the script (the scheduled task's account).
      The web site's own login (User Id=onlinestore ...) is deliberately not used: it should not be allowed to back up or restore.
      Pass -ConnectionString to use another login (for example a SQL login that is a member of db_backupoperator).
    #>
    param([Parameter(Mandatory)]$Target, [string]$ConnectionString = '')
    if ([string]::IsNullOrWhiteSpace($ConnectionString)) {
        $ConnectionString = "Server=$($Target.Server);Database=master;Integrated Security=SSPI;TrustServerCertificate=True;Connect Timeout=30"
    }
    [pscustomobject]@{ Server = $Target.Server; Database = $Target.Database; ConnectionString = $ConnectionString }
}

function Invoke-SqlCommandText {
    param([Parameter(Mandatory)]$Context, [Parameter(Mandatory)][string]$Sql, [switch]$Scalar)
    try { Add-Type -AssemblyName System.Data -ErrorAction Stop } catch { }
    if (-not ('System.Data.SqlClient.SqlConnection' -as [type])) {
        throw "System.Data.SqlClient is not available in this PowerShell. Run the script with Windows PowerShell 5.1 (powershell.exe)."
    }
    $connection = New-Object System.Data.SqlClient.SqlConnection $Context.ConnectionString
    try {
        $connection.Open()
        $command = $connection.CreateCommand()
        $command.CommandText = $Sql
        $command.CommandTimeout = 0                       # a big database can take a long time
        if ($Scalar) { return $command.ExecuteScalar() }
        $null = $command.ExecuteNonQuery()
    } finally { $connection.Dispose() }
}

function Get-SqlBackupFolder {
    <#
      SQL Server's own default backup folder (SQL Server 2019 and newer tell us). SQL Server can always write there, so the backup file is made
      there first and then moved next to the other files. Null when this SQL Server does not tell: the backup is then written straight to the set folder.
    #>
    param([Parameter(Mandatory)]$Context)
    $value = Invoke-SqlCommandText -Context $Context -Scalar -Sql "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(4000))"
    if ($null -eq $value -or $value -is [System.DBNull] -or [string]::IsNullOrWhiteSpace([string]$value)) { return $null }
    [string]$value
}

function Invoke-SqlBackup {
    <# BACKUP DATABASE with checksums. Compressed when this edition allows it. Returns $true when the file is compressed. #>
    param([Parameter(Mandatory)]$Context, [Parameter(Mandatory)][string]$Path, [string]$Label = 'OnlineStore backup')
    $db = ConvertTo-SqlName $Context.Database
    $file = ConvertTo-SqlText $Path
    $name = ConvertTo-SqlText $Label
    try {
        Invoke-SqlCommandText -Context $Context -Sql "BACKUP DATABASE $db TO DISK = $file WITH COMPRESSION, CHECKSUM, INIT, NAME = $name"
        return $true
    } catch {
        if ($_.Exception.Message -notmatch 'ompress') { throw }
        if (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue }
        Invoke-SqlCommandText -Context $Context -Sql "BACKUP DATABASE $db TO DISK = $file WITH CHECKSUM, INIT, NAME = $name"    # this edition cannot compress
        return $false
    }
}

function Invoke-SqlVerify {
    <# RESTORE VERIFYONLY: SQL Server reads the whole backup and checks its checksums, without restoring anything. #>
    param([Parameter(Mandatory)]$Context, [Parameter(Mandatory)][string]$Path)
    Invoke-SqlCommandText -Context $Context -Sql "RESTORE VERIFYONLY FROM DISK = $(ConvertTo-SqlText $Path) WITH CHECKSUM"
}

function Repair-SqlAppUser {
    <#
      After a restore onto ANOTHER server the database user of the web site is no longer tied to the server login of the same name ("orphaned user"),
      and the site cannot connect. This ties them together again. Nothing happens when the user or the login does not exist.
    #>
    param([Parameter(Mandatory)]$Context, [Parameter(Mandatory)][string]$UserName)
    $db = ConvertTo-SqlName $Context.Database
    $user = ConvertTo-SqlName $UserName
    $text = ConvertTo-SqlText $UserName
    Invoke-SqlCommandText -Context $Context -Sql ("USE $db; IF EXISTS (SELECT 1 FROM sys.database_principals WHERE name = $text) AND EXISTS (SELECT 1 FROM sys.server_principals WHERE name = $text) ALTER USER $user WITH LOGIN = $user")
}

function Invoke-SqlRestore {
    <# Replaces the database with the backup. Everyone is disconnected first, and the database is opened to all again at the end, whatever happens. #>
    param([Parameter(Mandatory)]$Context, [Parameter(Mandatory)][string]$Path)
    $db = ConvertTo-SqlName $Context.Database
    Invoke-SqlCommandText -Context $Context -Sql "ALTER DATABASE $db SET SINGLE_USER WITH ROLLBACK IMMEDIATE"
    try {
        Invoke-SqlCommandText -Context $Context -Sql "RESTORE DATABASE $db FROM DISK = $(ConvertTo-SqlText $Path) WITH REPLACE, CHECKSUM"
    } finally {
        Invoke-SqlCommandText -Context $Context -Sql "ALTER DATABASE $db SET MULTI_USER"
    }
}
