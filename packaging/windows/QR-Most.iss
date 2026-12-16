#define AppName "QR-мост"
#define ReleaseVersion "1.5.0"

#ifndef PayloadFolder
  #define PayloadFolder "..\..\artifacts\win-x64"
#endif

[Setup]
AppId={{BC683BB6-02C9-49AF-9FD3-63608D4FF25B}
AppName={#AppName}
AppVersion={#ReleaseVersion}
AppPublisher=Dlnety
AppPublisherURL=https://github.com/Dlnety/QR-bridge
AppSupportURL=https://github.com/Dlnety/QR-bridge/issues
AppUpdatesURL=https://github.com/Dlnety/QR-bridge/releases
DefaultDirName={localappdata}\Programs\QR-Most
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
WizardStyle=modern
SetupIconFile=..\..\src\QrMost.App\Assets\icon.ico
UninstallDisplayIcon={app}\QR-Most.exe
VersionInfoVersion={#ReleaseVersion}
VersionInfoDescription=Установщик QR-моста
OutputDir=..\..\artifacts
OutputBaseFilename=QR-Most-Windows-x64-Setup-{#ReleaseVersion}
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PayloadFolder}\QrMost.Desktop.exe"; DestDir: "{app}"; DestName: "QR-Most.exe"; Flags: ignoreversion
Source: "{#PayloadFolder}\*"; DestDir: "{app}"; Excludes: "QrMost.Desktop.exe,*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "licenses\dotnet-LICENSE.txt"; DestDir: "{app}\Licenses"; Flags: ignoreversion
Source: "licenses\dotnet-THIRD-PARTY-NOTICES.txt"; DestDir: "{app}\Licenses"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\QR-Most.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\QR-Most.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\QR-Most.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
