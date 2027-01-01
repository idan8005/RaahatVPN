#define AppName "Raahat VPN"
#ifndef AppVersion
  #define AppVersion "0.2.0"
#endif
#define AppPublisher "Raahat VPN"
#define AppExeName "RaahatVPN.exe"

[Setup]
AppId={{9B0AA69A-5A12-4B1C-A2C7-2D315F19A0C3}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\Raahat VPN
DefaultGroupName=Raahat VPN
OutputDir=..\artifacts\installer
OutputBaseFilename=RaahatVPN-Setup
SetupIconFile=..\src\RaahatVPN\Assets\raahat.ico
UninstallDisplayIcon={app}\{#AppExeName}
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=admin
DisableProgramGroupPage=yes
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName=Raahat VPN
VersionInfoCompany=Raahat VPN
VersionInfoDescription=Raahat VPN for Windows

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"; Flags: unchecked

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Raahat VPN"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\Raahat VPN"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Launch Raahat VPN"; Flags: nowait postinstall skipifsilent runascurrentuser

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\RaahatVPN\Sessions"
Type: filesandordirs; Name: "{localappdata}\RaahatVPN\ServerChecks"
Type: filesandordirs; Name: "{localappdata}\RaahatVPN\ConfigChecks"
Type: filesandordirs; Name: "{localappdata}\RaahatVPN\Runtime"
