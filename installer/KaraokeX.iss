; KaraokeX-Setup-<version>.exe. Built by tools/release.ps1, which passes AppVersion, BuildStamp, Source and Output.
#ifndef AppVersion
  #error Run tools\release.ps1
#endif

[Setup]
AppId={{7C1E0B52-5B3E-4B0C-9D0B-4B61F1B0A0C8}
AppName=KaraokeX
AppVersion={#AppVersion}
AppVerName=KaraokeX {#AppVersion}
AppPublisher=XMAN Studio
AppPublisherURL=https://xman4289.com/products/karaokex
AppSupportURL=https://xman4289.com/products/karaokex
VersionInfoVersion={#AppVersion}
VersionInfoProductTextVersion={#AppVersion}+{#BuildStamp}
; for this user only: no administrator needed, and updates can run by themselves
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\KaraokeX
DisableProgramGroupPage=yes
DisableDirPage=auto
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
LicenseFile=..\LICENSE.txt
SetupIconFile=..\src\KaraokeX.App\app.ico
UninstallDisplayIcon={app}\KaraokeX.exe
OutputDir={#Output}
OutputBaseFilename=KaraokeX-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
RestartApplications=no
ShowLanguageDialog=no

[Languages]
Name: "thai"; MessagesFile: "compiler:Languages\Thai.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"

[InstallDelete]
; files of an older version must not stay behind
Type: filesandordirs; Name: "{app}\web"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\KaraokeX"; Filename: "{app}\KaraokeX.exe"
Name: "{autodesktop}\KaraokeX"; Filename: "{app}\KaraokeX.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\KaraokeX.exe"; Description: "{cm:LaunchProgram,KaraokeX}"; Flags: nowait postinstall skipifsilent
; an update from inside the program (/SILENT) opens it again; /VERYSILENT does not
Filename: "{app}\KaraokeX.exe"; Flags: nowait; Check: UpdatedFromProgram

[Code]
function UpdatedFromProgram: Boolean;
begin
  Result := WizardSilent and (Pos('/VERYSILENT', Uppercase(GetCmdTail)) = 0);
end;
