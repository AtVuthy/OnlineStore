; OnlineStore-Setup.exe  (built by GitHub, see .github/workflows/package.yml; compiled with Inno Setup 6)
; Asks a few questions, then runs Setup-Wizard.ps1 which turns on IIS, installs the .NET Hosting Bundle,
; creates the database and installs the website. Run it again later to UPDATE (settings, photos and data are kept).
;
; Silent use (for tests / many PCs):  OnlineStore-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES /Port=8081 /SqlServer=localhost\SQLEXPRESS
; Answers that can be given on the command line: /SiteName= /InstallPath= /Port= /HostName= /AdminEmail= /SampleData=1 /StopDefaultWebSite=1
;   /CloudflareTunnel=1 /DbMode=auto|conn /SqlServer= /DbName= /SqlAdminUser= /SqlAdminPassword= /ConnectionString=

#ifndef SourceDir
  #define SourceDir "..\..\package\payload"
#endif
#define AppVersion GetEnv("APP_VERSION")
#if AppVersion == ""
  #define AppVersion "1.0"
#endif

[Setup]
AppId={{6B0B8E1E-5C1D-4E0A-9F0B-0A7E5B2D4C31}
AppName=OnlineStore
AppVersion={#AppVersion}
AppPublisher=OnlineStore
DefaultDirName={autopf}\OnlineStore Setup
DisableDirPage=yes
DisableProgramGroupPage=yes
DefaultGroupName=OnlineStore
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64compatible
ArchitecturesAllowed=x64compatible
OutputDir=..\..\package\out
OutputBaseFilename=OnlineStore-Setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
SetupLogging=yes
UninstallDisplayName=OnlineStore (website and setup files)
CloseApplications=no
RestartApplications=no

[Files]
Source: "{#SourceDir}\app\*"; DestDir: "{app}\app"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "{#SourceDir}\backup\*"; DestDir: "{app}\backup"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "{#SourceDir}\*.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\*.sql"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\*.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\appsettings.Production.example.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\VERSION.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\Setup guide (read me first)"; Filename: "{app}\SETUP-EXE-GUIDE.md"
Name: "{group}\Open the shop"; Filename: "http://localhost"

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Uninstall-OnlineStore.ps1"""; Flags: runhidden waituntilterminated; RunOnceId: "RemoveIisSite"

[Code]
var
  SitePage, SqlPage, ConnPage: TInputQueryWizardPage;
  OptPage: TInputOptionWizardPage;
  ModePage: TInputOptionWizardPage;
  IsUpdate: Boolean;
  OldPath, OldSite, OldPort: String;

function Cmd(Name, Default: String): String;
begin
  Result := ExpandConstant('{param:' + Name + '|' + Default + '}');
end;

function Flag(Name: String): Boolean;
var v: String;
begin
  v := Lowercase(Cmd(Name, '0'));
  Result := (v = '1') or (v = 'true') or (v = 'yes');
end;

function JsonEscape(S: String): String;
begin
  StringChangeEx(S, '\', '\\', True);
  StringChangeEx(S, '"', '\"', True);
  Result := S;
end;

function JsonBool(B: Boolean): String;
begin
  if B then Result := 'true' else Result := 'false';
end;

procedure InitializeWizard;
begin
  IsUpdate := RegQueryStringValue(HKLM64, 'Software\OnlineStore', 'InstallPath', OldPath) and FileExists(OldPath + '\appsettings.Production.json');
  if not RegQueryStringValue(HKLM64, 'Software\OnlineStore', 'SiteName', OldSite) then OldSite := 'OnlineStore';
  if not RegQueryStringValue(HKLM64, 'Software\OnlineStore', 'Port', OldPort) then OldPort := '80';
  if IsUpdate then
  begin
    WizardForm.WelcomeLabel2.Caption :=
      'OnlineStore is already installed in ' + OldPath + '.' + #13#10 + #13#10 +
      'This will UPDATE it to the new version. Your settings, photos, orders and database are kept.' + #13#10 + #13#10 +
      'Tip: make a backup first (see SETUP-EXE-GUIDE.md). Click Next to continue.';
  end
  else
  begin
    WizardForm.WelcomeLabel2.Caption :=
      'This will install the OnlineStore website on this computer with IIS, step by step:' + #13#10 + #13#10 +
      '  1. turn on IIS (the web server of Windows)' + #13#10 +
      '  2. install the .NET 10 Hosting Bundle (needs the internet)' + #13#10 +
      '  3. create the database on your SQL Server (SQL Server Express is fine)' + #13#10 +
      '  4. install the website and start it' + #13#10 + #13#10 +
      'You need: Windows 10/11 Pro or Windows Server, and SQL Server (or SQL Server Express) already installed. About 10 minutes.';
  end;

  SitePage := CreateInputQueryPage(wpWelcome, 'The website', 'Where and how should the website run?', 'The suggested answers are fine for a test on your own PC.');
  SitePage.Add('Website name in IIS (no spaces):', False);
  SitePage.Add('Install folder:', False);
  SitePage.Add('Port (80 = the normal web address, no port needed):', False);
  SitePage.Add('Domain name (leave empty for a test on this PC):', False);
  SitePage.Add('Admin e-mail (this is the admin login name):', False);
  SitePage.Values[0] := Cmd('SiteName', 'OnlineStore');
  SitePage.Values[1] := Cmd('InstallPath', 'C:\inetpub\OnlineStore');
  SitePage.Values[2] := Cmd('Port', '80');
  SitePage.Values[3] := Cmd('HostName', '');
  SitePage.Values[4] := Cmd('AdminEmail', 'admin@onlinestore.local');

  OptPage := CreateInputOptionPage(SitePage.ID, 'Options', 'Choose what you want', 'You can change these later.', False, False);
  OptPage.Add('Add demo shops and products (good for a test, never for the real shop)');
  OptPage.Add('Stop the "Default Web Site" of IIS (needed when you use port 80)');
  OptPage.Add('I will use a free Cloudflare tunnel on this PC to open the site from my phone');
  OptPage.Values[0] := Flag('SampleData');
  OptPage.Values[1] := Flag('StopDefaultWebSite') or (Cmd('Port', '80') = '80');
  OptPage.Values[2] := Flag('CloudflareTunnel');

  ModePage := CreateInputOptionPage(OptPage.ID, 'The database', 'Where is your SQL Server?', 'The shop keeps products, orders and accounts in SQL Server.', True, False);
  ModePage.Add('SQL Server on THIS computer (recommended): create the database for me. No database password is needed.');
  ModePage.Add('Another SQL Server: I will type its connection string.');
  ModePage.SelectedValueIndex := 0;
  if Lowercase(Cmd('DbMode', 'auto')) = 'conn' then ModePage.SelectedValueIndex := 1;

  SqlPage := CreateInputQueryPage(ModePage.ID, 'The database', 'SQL Server on this computer', 'Your Windows account creates the database. Only fill the last two boxes if Windows says "no permission".');
  SqlPage.Add('SQL Server name (SQL Server Express: localhost\SQLEXPRESS):', False);
  SqlPage.Add('Database name:', False);
  SqlPage.Add('SQL administrator login (optional, for example sa):', False);
  SqlPage.Add('Its password:', True);
  SqlPage.Values[0] := Cmd('SqlServer', 'localhost\SQLEXPRESS');
  SqlPage.Values[1] := Cmd('DbName', 'OnlineStoreDB');
  SqlPage.Values[2] := Cmd('SqlAdminUser', '');
  SqlPage.Values[3] := Cmd('SqlAdminPassword', '');

  ConnPage := CreateInputQueryPage(SqlPage.ID, 'The database', 'Connection string', 'Example: Server=db.mycompany.com;Database=OnlineStoreDB;User Id=onlinestore;Password=...;TrustServerCertificate=True;MultipleActiveResultSets=true');
  ConnPage.Add('Connection string:', False);
  ConnPage.Values[0] := Cmd('ConnectionString', '');
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if IsUpdate and ((PageID = SitePage.ID) or (PageID = OptPage.ID) or (PageID = ModePage.ID) or (PageID = SqlPage.ID) or (PageID = ConnPage.ID)) then Result := True;
  if (not IsUpdate) and (PageID = SqlPage.ID) and (ModePage.SelectedValueIndex = 1) then Result := True;
  if (not IsUpdate) and (PageID = ConnPage.ID) and (ModePage.SelectedValueIndex = 0) then Result := True;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var port: Integer;
begin
  Result := True;
  if CurPageID = SitePage.ID then
  begin
    port := StrToIntDef(SitePage.Values[2], 0);
    if (port < 1) or (port > 65535) then begin MsgBox('The port must be a number from 1 to 65535 (for example 80).', mbError, MB_OK); Result := False; Exit; end;
    if (Trim(SitePage.Values[0]) = '') or (Pos(' ', Trim(SitePage.Values[0])) > 0) then begin MsgBox('Please type a website name without spaces, for example OnlineStore.', mbError, MB_OK); Result := False; Exit; end;
    if Pos('@', SitePage.Values[4]) < 2 then begin MsgBox('Please type a real e-mail address for the admin login.', mbError, MB_OK); Result := False; Exit; end;
  end;
  if CurPageID = ConnPage.ID then
  begin
    if Trim(ConnPage.Values[0]) = '' then begin MsgBox('Please type the connection string of your SQL Server.', mbError, MB_OK); Result := False; end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  json, pf, log, mode, ps: String;
  rc: Integer;
begin
  if CurStep <> ssPostInstall then Exit;
  pf := ExpandConstant('{tmp}\onlinestore-answers.json');
  log := ExpandConstant('{app}\setup-log.txt');
  if ModePage.SelectedValueIndex = 1 then mode := 'conn' else mode := 'auto';
  if IsUpdate then
    json := '{ "SiteName": "' + JsonEscape(OldSite) + '", "InstallPath": "' + JsonEscape(OldPath) + '", "Port": ' + IntToStr(StrToIntDef(OldPort, 80)) + ' }'
  else
    json := '{ "SiteName": "' + JsonEscape(Trim(SitePage.Values[0])) + '", "InstallPath": "' + JsonEscape(Trim(SitePage.Values[1])) + '", "Port": ' + IntToStr(StrToIntDef(SitePage.Values[2], 80)) +
      ', "HostName": "' + JsonEscape(Trim(SitePage.Values[3])) + '", "AdminEmail": "' + JsonEscape(Trim(SitePage.Values[4])) + '"' +
      ', "SampleData": ' + JsonBool(OptPage.Values[0]) + ', "StopDefaultWebSite": ' + JsonBool(OptPage.Values[1]) + ', "CloudflareTunnel": ' + JsonBool(OptPage.Values[2]) +
      ', "DbMode": "' + mode + '", "SqlServer": "' + JsonEscape(Trim(SqlPage.Values[0])) + '", "DbName": "' + JsonEscape(Trim(SqlPage.Values[1])) + '"' +
      ', "SqlAdminUser": "' + JsonEscape(Trim(SqlPage.Values[2])) + '", "SqlAdminPassword": "' + JsonEscape(SqlPage.Values[3]) + '"' +
      ', "ConnectionString": "' + JsonEscape(Trim(ConnPage.Values[0])) + '" }';
  SaveStringToFile(pf, json, False);
  ps := '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\Setup-Wizard.ps1') + '" -ParamsFile "' + pf + '" -LogFile "' + log + '"';
  if not WizardSilent then ps := ps + ' -Pause';
  WizardForm.StatusLabel.Caption := 'Setting up IIS, the database and the website. A black window shows the steps...';
  if not Exec('powershell.exe', ps, '', SW_SHOW, ewWaitUntilTerminated, rc) then rc := 99;
  DeleteFile(pf);   // it can contain a password
  if rc <> 0 then
  begin
    SuppressibleMsgBox('The setup did not finish.' + #13#10 + #13#10 + 'The black window showed the reason. The full log is here:' + #13#10 + log + #13#10 + #13#10 +
      'Fix the problem and run OnlineStore-Setup.exe again: it continues where it stopped, nothing is lost.', mbError, MB_OK, IDOK);
    Exit;
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpFinished then
    WizardForm.FinishedLabel.Caption := 'Setup is finished (or see the black window / setup-log.txt if it reported a problem).' + #13#10 + #13#10 +
      'Open http://localhost in your browser. The admin e-mail and password were shown in the black window and are saved in appsettings.Production.json in the install folder. Read SETUP-EXE-GUIDE.md for the next steps.';
end;
