; Builds the Windows installer with Inno Setup 6:
;   ISCC /DAppVersion=1.0.0 installer\pdftool.iss     (after dotnet publish ... -o publish)
; It installs for the current user only, so it never needs an administrator.
#ifndef AppVersion
  #error Pass the version: /DAppVersion=1.0.0
#endif

[Setup]
; Never change AppId: it is how a newer installer finds and updates the installed copy.
AppId={{7E0B7C52-3C0F-4E0B-9B57-6D0C5B1F2A94}
AppName=PDF Tool
AppVersion={#AppVersion}
AppVerName=PDF Tool {#AppVersion}
AppPublisher=Nathan Call Tech LLC
VersionInfoVersion={#AppVersion}
SourceDir=..
OutputDir=release
OutputBaseFilename=PDF-Tool-Setup-{#AppVersion}
SetupIconFile=src\PdfTool.App\app.ico
UninstallDisplayIcon={app}\pdftool.exe
DefaultDirName={autopf}\PDF Tool
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.14393
ChangesEnvironment=yes
WizardStyle=modern
Compression=lzma2
SolidCompression=yes

[Tasks]
Name: "path"; Description: "Let PowerShell and Command Prompt run ""pdftool"" from any folder"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "publish\pdftool.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "THIRD-PARTY-LICENSES.txt"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
; Where 1.0.0 kept them.
Type: filesandordirs; Name: "{app}\licenses"

[Icons]
Name: "{autoprograms}\PDF Tool"; Filename: "{app}\pdftool.exe"
Name: "{autodesktop}\PDF Tool"; Filename: "{app}\pdftool.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\pdftool.exe"; Description: "{cm:LaunchProgram,PDF Tool}"; Flags: nowait postinstall skipifsilent

[Code]
{ Adds the program's folder to the user's PATH, or takes it out. Every other entry is left as it is. }
procedure SetOnPath(Wanted: Boolean);
var
  Path, Padded, Folder: String;
  Found: Integer;
begin
  Folder := ExpandConstant('{app}');
  if not RegQueryStringValue(HKCU, 'Environment', 'Path', Path) then
  begin
    { There but unreadable: don't risk replacing it. }
    if RegValueExists(HKCU, 'Environment', 'Path') then Exit;
    Path := '';
  end;

  Padded := ';' + Path + ';';
  Found := Pos(';' + Uppercase(Folder) + ';', Uppercase(Padded));
  if Wanted = (Found > 0) then Exit;

  if Wanted then
  begin
    if (Path <> '') and (Path[Length(Path)] <> ';') then Path := Path + ';';
    Path := Path + Folder;
  end
  else
  begin
    Delete(Padded, Found, Length(Folder) + 1);
    Path := Copy(Padded, 2, Length(Padded) - 2);
  end;
  RegWriteExpandStringValue(HKCU, 'Environment', 'Path', Path);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then SetOnPath(WizardIsTaskSelected('path'));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then SetOnPath(False);
end;
