; SPDX-License-Identifier: GPL-2.0-or-later
#ifndef PublishDir
  #define PublishDir "artifacts\Weims-Manager-2.0.0-preview.1"
#endif
[Setup]
AppId={{E8E74513-80F4-453E-8183-5CD70BC29070}
AppName=Weims Manager Preview
AppVersion=2.0.0-preview.1
VersionInfoVersion=2.0.0.0
VersionInfoProductVersion=2.0.0.0
VersionInfoProductTextVersion=2.0.0-preview.1
AppVerName=Weims Manager Preview 2.0.0-preview.1
AppPublisher=Weims contributors
AppPublisherURL=https://github.com/H0yeR404/weims-vgpu
AppSupportURL=https://github.com/H0yeR404/weims-vgpu/issues
DefaultDirName={localappdata}\Programs\Weims Manager Preview
DefaultGroupName=Weims Manager Preview
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19041
OutputDir=artifacts\release
OutputBaseFilename=Weims-Manager-2.0.0-preview.1-Setup-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=Weims.Manager\Assets\weims.ico
LicenseFile=..\LICENSE
UninstallDisplayIcon={app}\Weims.Manager.exe
CloseApplications=no
RestartApplications=no
LanguageDetectionMethod=none
UsePreviousLanguage=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Icons]
Name: "{group}\Weims Manager Preview"; Filename: "{app}\Weims.Manager.exe"; IconFilename: "{app}\Weims.Manager.exe"
Name: "{autodesktop}\Weims Manager Preview"; Filename: "{app}\Weims.Manager.exe"; IconFilename: "{app}\Weims.Manager.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Weims.Manager.exe"; Description: "{cm:LaunchProgram,Weims Manager Preview}"; Flags: nowait postinstall skipifsilent

; User preferences, downloaded runtimes and VM files are intentionally not owned by uninstall.
[CustomMessages]
english.InUse=Close Weims Manager Preview and its VMs before continuing.
chinesesimplified.InUse=请先关闭 Weims Manager Preview 及其虚拟机。
japanese.InUse=Weims Manager Preview とその仮想マシンを終了してください。
english.StableDir=Choose a different directory. This directory contains the stable version.
chinesesimplified.StableDir=此目录已有正式版，请选择其他目录。
japanese.StableDir=このフォルダーには安定版があります。別のフォルダーを選択してください。

[Code]
function Available(const Name: String): Boolean;
var F: TFileStream;
begin
  Result := True;
  if not FileExists(Name) then exit;
  try
    F := TFileStream.Create(Name, fmOpenReadWrite or fmShareExclusive);
    F.Free;
  except
    Result := False;
  end;
end;

{ Only this copy can block setup. A VM in another installation owns its own
  broker and driver helper. Do not kill processes by image name. }
function PreviewIdle: Boolean;
begin
  Result := Available(ExpandConstant('{app}\Weims.Manager.exe')) and
            Available(ExpandConstant('{app}\Weims.Broker.exe')) and
            Available(ExpandConstant('{app}\Weims.Usb.exe')) and
            Available(ExpandConstant('{app}\Weims.Cli.exe'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Stable: String;
begin
  Result := '';
  if RegQueryStringValue(HKCU,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{BB2BC22A-61BD-4C46-9013-0492F18F722D}_is1',
    'InstallLocation', Stable) and (CompareText(RemoveBackslashUnlessRoot(Stable), RemoveBackslashUnlessRoot(ExpandConstant('{app}'))) = 0) then
    Result := CustomMessage('StableDir')
  else if not PreviewIdle then
    Result := CustomMessage('InUse');
end;

function InitializeUninstall: Boolean;
begin
  Result := PreviewIdle;
  if not Result then SuppressibleMsgBox(CustomMessage('InUse'), mbError, MB_OK, IDOK);
end;
