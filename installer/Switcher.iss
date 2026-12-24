#ifndef MyAppVersion
  #define MyAppVersion "1.3.2"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\framework-dependent"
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

[CustomMessages]
english.DotNetMissingPrompt=Switcher requires .NET 10 Desktop Runtime (x64), which was not detected on this PC.%n%nClick Yes to open the official Microsoft download page and exit setup, or No to continue installing anyway.
russian.DotNetMissingPrompt=Для работы Switcher требуется .NET 10 Desktop Runtime (x64), который не найден на этом ПК.%n%nНажмите «Да», чтобы открыть официальную страницу загрузки Microsoft и закрыть установщик, или «Нет», чтобы продолжить установку.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "portable"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Switcher"; Filename: "{app}\Switcher.exe"
Name: "{autodesktop}\Switcher"; Filename: "{app}\Switcher.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Switcher.exe"; Description: "{cm:LaunchProgram,Switcher}"; Flags: nowait postinstall skipifsilent

[Code]
function HasDotNet10InRegistry(RootKey: Integer): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetValueNames(RootKey, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
  begin
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      if Pos('10.', Names[I]) = 1 then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
end;

function IsDotNet10DesktopInstalled(): Boolean;
var
  FindRec: TFindRec;
begin
  Result := HasDotNet10InRegistry(HKLM32) or HasDotNet10InRegistry(HKLM64);
  if Result then
    Exit;

  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        begin
          Result := True;
          Exit;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function InitializeSetup(): Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;
  if IsDotNet10DesktopInstalled() or WizardSilent() then
    Exit;

  if MsgBox(CustomMessage('DotNetMissingPrompt'), mbConfirmation, MB_YESNO) = IDYES then
  begin
    ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/10.0', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    Result := False;
  end;
end;
