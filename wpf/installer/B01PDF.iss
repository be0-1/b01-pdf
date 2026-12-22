#define AppVersion "2.0.00"
[Setup]
AppId={{D9766A7B-123B-426D-8E04-108F11816A65}
AppName=B01PDF
AppVersion={#AppVersion}
AppPublisher=BE0X01
DefaultDirName={autopf}\B01PDF
DefaultGroupName=B01PDF
PrivilegesRequired=admin
SetupIconFile=..\src\B01PDF.ico
OutputDir=..\dist\installer
OutputBaseFilename=B01PDF-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\B01PDF.exe
[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
[Files]
Source: "..\dist\B01PDF\*"; DestDir: "{app}"; Excludes: "settings.json,settings.ini"; Flags: ignoreversion recursesubdirs createallsubdirs
[InstallDelete]
Type: filesandordirs; Name: "{app}\_internal"
[Icons]
Name: "{group}\B01PDF"; Filename: "{app}\B01PDF.exe"
Name: "{autodesktop}\B01PDF"; Filename: "{app}\B01PDF.exe"; Tasks: desktopicon
[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked
[Run]
Filename: "{app}\B01PDF.exe"; Description: "{cm:LaunchProgram,B01PDF}"; Flags: nowait postinstall skipifsilent
