#ifndef MyAppVersion
  #define MyAppVersion "1.3.1"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\standalone"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

[Setup]
AppId={{8F4B5D32-9C7E-4A31-A2D8-7E51C82F4A19}
AppName=Switcher
AppVersion={#MyAppVersion}
AppVerName=Switcher {#MyAppVersion}
AppPublisher=Switcher
AppPublisherURL=https://github.com/renwixx/LayoutSwitcher
AppSupportURL=https://github.com/renwixx/LayoutSwitcher/issues
DefaultDirName={autopf}\Switcher
DefaultGroupName=Switcher
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
OutputDir={#OutputDir}
OutputBaseFilename=Switcher-{#MyAppVersion}-Setup-win-x64
SetupIconFile=..\ico\icon.ico
UninstallDisplayIcon={app}\Switcher.exe
UninstallDisplayName=Switcher
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
AppMutex=Local\Switcher_SingleInstance_Mutex
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\Switcher.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\layouts.yaml"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Switcher"; Filename: "{app}\Switcher.exe"
Name: "{autodesktop}\Switcher"; Filename: "{app}\Switcher.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Switcher.exe"; Description: "{cm:LaunchProgram,Switcher}"; Flags: nowait postinstall skipifsilent
