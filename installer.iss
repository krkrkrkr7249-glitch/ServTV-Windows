; ServTV Windows Setup Script (Inno Setup)
[Setup]
AppId={{8F6E2A19-4C3B-4B7A-9C9D-5E2A1D0F7B41}
AppName=ServTV
AppVersion=2.1
AppPublisher=SERV Store
DefaultDirName={autopf}\ServTV
DefaultGroupName=ServTV
AllowNoIcons=yes
OutputDir=dist
OutputBaseFilename=ServTV-Setup
SetupIconFile=app.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut for ServTV"; GroupDescription: "Additional icons:"; Flags: checkedonce

[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\ServTV"; Filename: "{app}\ServTV.exe"; IconFilename: "{app}\app.ico"
Name: "{autodesktop}\ServTV"; Filename: "{app}\ServTV.exe"; IconFilename: "{app}\app.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\ServTV.exe"; Description: "Launch ServTV"; Flags: nowait postinstall skipifsilent
