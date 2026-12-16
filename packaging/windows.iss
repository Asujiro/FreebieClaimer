#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

#ifndef PublishDir
  #define PublishDir "..\artifacts\win-x64"
#endif

[Setup]
AppId={{B8F4E2A1-6C3D-4A9E-9F12-7D4C5E8A1B3F}
AppName=Freebie Claimer
AppVersion={#AppVersion}
AppPublisher=Asujiro
AppPublisherURL=https://github.com/Asujiro/FreebieClaimer
DefaultDirName={autopf}\FreebieClaimer
DefaultGroupName=Freebie Claimer
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts\windows
OutputBaseFilename=FreebieClaimer-Setup
SetupIconFile=..\Assets\app_icon.ico
UninstallDisplayIcon={app}\FreebieClaimer.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Freebie Claimer"; Filename: "{app}\FreebieClaimer.exe"
Name: "{autodesktop}\Freebie Claimer"; Filename: "{app}\FreebieClaimer.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\FreebieClaimer.exe"; Description: "{cm:LaunchProgram,Freebie Claimer}"; Flags: nowait postinstall skipifsilent
