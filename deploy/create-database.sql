/* ---------------------------------------------------------------------------
   OnlineStore - database and login for the website.
   Run in SQL Server Management Studio (SSMS) connected as an administrator.
   Choose ONE option below. Change the password before running Option A.
   --------------------------------------------------------------------------- */

-- 1. The database
IF DB_ID(N'OnlineStoreDB') IS NULL
    CREATE DATABASE OnlineStoreDB;
GO

/* ---- Option A: SQL Server login (works when SQL Server is on the same or another server) ---- */
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'onlinestore')
    CREATE LOGIN onlinestore WITH PASSWORD = N'Change_This_Str0ng_Password!', CHECK_POLICY = ON;
GO
USE OnlineStoreDB;
GO
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'onlinestore')
    CREATE USER onlinestore FOR LOGIN onlinestore;
-- db_owner is needed so the website can create and upgrade its own tables on start-up.
ALTER ROLE db_owner ADD MEMBER onlinestore;
GO
/* Connection string for Option A:
   Server=localhost;Database=OnlineStoreDB;User Id=onlinestore;Password=Change_This_Str0ng_Password!;TrustServerCertificate=True;MultipleActiveResultSets=true
   (SQL Server Express: Server=localhost\SQLEXPRESS) */


/* ---- Option B: Windows login for the IIS app pool (SQL Server on the SAME server, no password) ----
   Run AFTER Install-OnlineStore.ps1 has created the app pool, or create the pool first.

USE master;
CREATE LOGIN [IIS APPPOOL\OnlineStore] FROM WINDOWS;
GO
USE OnlineStoreDB;
CREATE USER [IIS APPPOOL\OnlineStore] FOR LOGIN [IIS APPPOOL\OnlineStore];
ALTER ROLE db_owner ADD MEMBER [IIS APPPOOL\OnlineStore];
GO

   Connection string for Option B:
   Server=localhost;Database=OnlineStoreDB;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true
*/
