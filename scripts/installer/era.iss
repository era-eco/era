; ERA Development Kit (EDK) — Inno Setup 6 Single-File Windows Installer
; Publisher: AISDOP (https://aisdop.tech)

#ifndef MyAppVersion
  #define MyAppVersion "0.3.0"
#endif
#ifndef StageDir
  #define StageDir "..\..\dist\era-0.3.0-win-x64"
#endif
#ifndef OutDir
  #define OutDir "..\..\dist"
#endif

#define MyAppName "ERA Development Kit (EDK)"
#define MyAppPublisher "AISDOP"
#define MyAppURL "https://era.aimat-aisdop.workers.dev"

[Setup]
AppId={{8E9A7410-4E72-4F55-9C6E-A15D0F030001}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL=https://aisdop.tech
AppSupportURL={#MyAppURL}/docs.html
AppUpdatesURL={#MyAppURL}/download.html
DefaultDirName={autopf}\Era
DefaultGroupName=ERA Development Kit
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
LicenseFile=..\..\LICENSE
OutputDir={#OutDir}
OutputBaseFilename=era-{#MyAppVersion}-windows-x64-setup
SetupIconFile=..\..\assets\icons\era-file.ico
UninstallDisplayIcon={app}\assets\icons\era-file.ico
UninstallDisplayName={#MyAppName} {#MyAppVersion}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} Setup
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoCopyright=Copyright (c) 2026 AISDOP
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ChangesEnvironment=yes
ChangesAssociations=yes
DisableProgramGroupPage=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
FinishedLabel=Setup has finished installing [name] on your computer.%n%nIMPORTANT: If Visual Studio Code or a terminal window was already open, close and reopen it once so it loads the new 'era' command from PATH.

[Tasks]
Name: "addtopath"; Description: "Add ERA to PATH and set ERA_EDK_DIR (recommended)"; GroupDescription: "Environment:"
Name: "desktopicon"; Description: "Create an ERA UDE desktop shortcut"; GroupDescription: "Shortcuts:"
Name: "associate"; Description: "Associate .era source files with ERA UDE"; GroupDescription: "File associations:"
Name: "vscodeext"; Description: "Install ERA extension for Visual Studio Code (if VS Code is installed)"; GroupDescription: "Editor integration:"

[Files]
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\ERA Development Environment (UDE)"; Filename: "{app}\ude.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\assets\icons\era-file.ico"; Comment: "Open ERA Local UDE"
Name: "{autodesktop}\ERA UDE"; Filename: "{app}\ude.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\assets\icons\era-file.ico"; Comment: "Open ERA Local UDE"; Tasks: desktopicon

[Registry]
; Optional .era file association under current user/admin root (auto-removed on uninstall)
Root: HKA; Subkey: "Software\Classes\.era"; ValueType: string; ValueName: ""; ValueData: "AISDOP.EraSourceFile"; Flags: uninsdeletevalue; Tasks: associate
Root: HKA; Subkey: "Software\Classes\AISDOP.EraSourceFile"; ValueType: string; ValueName: ""; ValueData: "ERA Source File"; Flags: uninsdeletekey; Tasks: associate
Root: HKA; Subkey: "Software\Classes\AISDOP.EraSourceFile\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\assets\icons\era-file.ico,0"; Tasks: associate
Root: HKA; Subkey: "Software\Classes\AISDOP.EraSourceFile\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\ude.cmd"" ""%1"""; Tasks: associate

[Code]
function GetEnvRootKey(): Integer;
begin
  if IsAdminInstallMode then
    Result := HKLM
  else
    Result := HKCU;
end;

function GetEnvSubKey(): String;
begin
  if IsAdminInstallMode then
    Result := 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment'
  else
    Result := 'Environment';
end;

function NormalizeEntry(const S: String): String;
var
  T: String;
begin
  T := Trim(S);
  while (Length(T) > 0) and (T[Length(T)] = '\') do
    Delete(T, Length(T), 1);
  Result := Uppercase(T);
end;

function RemoveEntryFromPathString(const CurrentPath, TargetDir: String): String;
var
  Remaining, Token, TargetNorm: String;
  SepPos: Integer;
begin
  Result := '';
  TargetNorm := NormalizeEntry(TargetDir);
  Remaining := CurrentPath;
  while Length(Remaining) > 0 do
  begin
    SepPos := Pos(';', Remaining);
    if SepPos > 0 then
    begin
      Token := Trim(Copy(Remaining, 1, SepPos - 1));
      Delete(Remaining, 1, SepPos);
    end
    else
    begin
      Token := Trim(Remaining);
      Remaining := '';
    end;
    if (Length(Token) > 0) and (NormalizeEntry(Token) <> TargetNorm) then
    begin
      if Length(Result) > 0 then
        Result := Result + ';' + Token
      else
        Result := Token;
    end;
  end;
end;

procedure AddEraEnvironment();
var
  RootKey: Integer;
  SubKey, CurPath, CleanPath, NewPath, BinDir, EdkDir: String;
begin
  RootKey := GetEnvRootKey();
  SubKey := GetEnvSubKey();
  BinDir := ExpandConstant('{app}\bin');
  EdkDir := ExpandConstant('{app}\edk');

  if not RegQueryStringValue(RootKey, SubKey, 'Path', CurPath) then
    CurPath := '';
  CleanPath := RemoveEntryFromPathString(CurPath, BinDir);
  if Length(CleanPath) > 0 then
    NewPath := CleanPath + ';' + BinDir
  else
    NewPath := BinDir;

  RegWriteExpandStringValue(RootKey, SubKey, 'Path', NewPath);
  RegWriteStringValue(RootKey, SubKey, 'ERA_EDK_DIR', EdkDir);
end;

procedure RemoveEraEnvironment();
var
  RootKey: Integer;
  SubKey, CurPath, NewPath, CurEdk, BinDir, EdkDir: String;
begin
  RootKey := GetEnvRootKey();
  SubKey := GetEnvSubKey();
  BinDir := ExpandConstant('{app}\bin');
  EdkDir := ExpandConstant('{app}\edk');

  if RegQueryStringValue(RootKey, SubKey, 'Path', CurPath) then
  begin
    NewPath := RemoveEntryFromPathString(CurPath, BinDir);
    if NewPath <> CurPath then
      RegWriteExpandStringValue(RootKey, SubKey, 'Path', NewPath);
  end;

  if RegQueryStringValue(RootKey, SubKey, 'ERA_EDK_DIR', CurEdk) then
  begin
    if NormalizeEntry(CurEdk) = NormalizeEntry(EdkDir) then
      RegDeleteValue(RootKey, SubKey, 'ERA_EDK_DIR');
  end;
end;

function FindVsCodeCli(): String;
var
  Cand: String;
begin
  Result := '';
  Cand := ExpandConstant('{localappdata}\Programs\Microsoft VS Code\bin\code.cmd');
  if FileExists(Cand) then begin Result := Cand; Exit; end;
  Cand := ExpandConstant('{commonpf64}\Microsoft VS Code\bin\code.cmd');
  if FileExists(Cand) then begin Result := Cand; Exit; end;
  Cand := ExpandConstant('{commonpf32}\Microsoft VS Code\bin\code.cmd');
  if FileExists(Cand) then begin Result := Cand; Exit; end;
end;

procedure TryInstallVsCodeExtension();
var
  VsixPath, CodeCmd: String;
  ResultCode: Integer;
begin
  VsixPath := ExpandConstant('{app}\tools\era-language-ude-{#MyAppVersion}.vsix');
  if not FileExists(VsixPath) then Exit;
  CodeCmd := FindVsCodeCli();
  if CodeCmd = '' then Exit;
  Exec('cmd.exe', '/c ""' + CodeCmd + '" --install-extension "' + VsixPath + '" --force"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    if WizardIsTaskSelected('addtopath') then
      AddEraEnvironment();
    if WizardIsTaskSelected('vscodeext') then
      TryInstallVsCodeExtension();
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    RemoveEraEnvironment();
  end;
end;
