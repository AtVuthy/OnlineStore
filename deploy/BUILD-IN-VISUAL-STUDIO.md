# Build and run OnlineStore yourself in Visual Studio

This is for **developing and testing on your own PC**. To install the shop on IIS use `OnlineStore-Setup.exe` (`SETUP-EXE-GUIDE.md`).

## 1. Install the tools (once)

| Tool | Why | Where |
|---|---|---|
| **Visual Studio 2026** (Community is free) | .NET 10 needs it. Visual Studio 2022 cannot build .NET 10 projects. | https://visualstudio.microsoft.com |
| Workload **ASP.NET and web development** | Tick it in the Visual Studio installer. It brings the .NET 10 SDK. | Visual Studio Installer > Modify |
| Workload **Data storage and processing** (optional) | Gives you SQL Server **LocalDB**, the free database the project uses by default. | Visual Studio Installer > Modify |
| **Git** | To download the code (Visual Studio has it built in). | |

No Visual Studio? Install the **.NET 10 SDK** (https://dotnet.microsoft.com/download) and use a terminal: `dotnet run` (see the end).

## 2. Get the code

- In Visual Studio: **Clone a repository**, paste your GitHub address (`https://github.com/AtVuthy/OnlineStore`), choose a folder, **Clone**. Make sure the branch is **main**.
- Or download the ZIP from GitHub (Code > Download ZIP) and extract it.

## 3. Open the project

**File > Open > Project/Solution**, choose **`OnlineStore.csproj`** (there is no .sln file: that is normal). Wait while Visual Studio restores the NuGet packages (the status bar at the bottom).

## 4. Check the database

Open `appsettings.json`. The default is LocalDB, and needs nothing else:

```text
Server=(localdb)\MSSQLLocalDB;Database=OnlineStoreDB;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True
```

To use SQL Server Express instead, change it to `Server=localhost\SQLEXPRESS;Database=OnlineStoreDB;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True`.
Better: keep your own copy out of Git. Right-click the project > **Manage User Secrets** and put it there:
```json
{ "ConnectionStrings": { "DefaultConnection": "Server=localhost\\SQLEXPRESS;Database=OnlineStoreDB;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True" } }
```

## 5. Run

1. In the top bar the run button must say **OnlineStore** (not IIS Express). The project's `Properties/launchSettings.json` sets it to **Development** mode on `http://localhost:5080`.
2. Press **F5** (with debugging) or **Ctrl+F5** (without).
3. The **first start** creates the database and the demo data by itself (about 30 seconds). Your browser opens at http://localhost:5080.

**Demo accounts** (Development mode only, no two-step login needed):

| Role | E-mail | Password |
|---|---|---|
| Admin | admin@onlinestore.local | Admin@12345 |
| Seller | seller@onlinestore.local | Seller@12345 |
| Buyer | buyer@onlinestore.local | Buyer@12345 |
| Driver | driver@onlinestore.local | Driver@12345 |

## 6. Build, test, publish

- **Build:** menu **Build > Build Solution** (Ctrl+Shift+B). The result is in `bin\Debug\net10.0`.
- **Tests:** **File > Open > Project/Solution** `tests\OnlineStore.Tests\OnlineStore.Tests.csproj`, then **Test > Run All Tests**. (They use an in-memory SQLite database, no SQL Server needed.)
- **Publish a copy for IIS by hand:** right-click the project > **Publish** > **Folder** > a folder such as `C:\Publish\OnlineStore` > **Publish**. Copy the result to the server with `Install-OnlineStore.ps1` (`DEPLOY-WINDOWS.md`). Normally the **GitHub package** does this for you.
- **Release build in a terminal:** `dotnet publish OnlineStore.csproj -c Release -o C:\Publish\OnlineStore`

## 7. Changing the database (migrations)

When you change a model class, make a migration: **Tools > NuGet Package Manager > Package Manager Console**:
```powershell
Add-Migration NameOfChange -OutputDir Data/Migrations
Update-Database
```
(or in a terminal: `dotnet tool install --global dotnet-ef`, then `dotnet ef migrations add NameOfChange -o Data/Migrations`). The site also applies new migrations by itself when it starts.

## Problems

| Message | What to do |
|---|---|
| **The current .NET SDK does not support targeting .NET 10** | You use Visual Studio 2022. Install Visual Studio 2026, or build with the terminal and the .NET 10 SDK. |
| **A network-related or instance-specific error ... LocalDB** | Install the *Data storage and processing* workload, or point the connection string to SQL Server Express (step 4). |
| **Seed:AdminPassword is missing** | The site started in Production mode. Choose the **OnlineStore** profile (step 5), or set the environment variable `ASPNETCORE_ENVIRONMENT=Development`. |
| **Port already in use** | Change the port in `Properties/launchSettings.json` (`applicationUrl`). |
| Page looks old after a change | Hard refresh with **Ctrl+F5**. |

## Terminal only (no Visual Studio)

```powershell
cd path\to\OnlineStore
dotnet run --launch-profile OnlineStore
```
