; SPDX-License-Identifier: GPL-2.0-or-later
#ifndef PublishDir
  #define PublishDir "artifacts\Weims-Manager-1.5.0"
#endif
[Setup]
AppId={{BB2BC22A-61BD-4C46-9013-0492F18F722D}
AppName=Weims Manager
AppVersion=1.5.0
VersionInfoVersion=1.5.0.0
VersionInfoProductVersion=1.5.0.0
VersionInfoProductTextVersion=1.5.0
AppVerName=Weims Manager 1.5.0
AppPublisher=Weims contributors
AppPublisherURL=https://github.com/H0yeR404/weims-vgpu
AppSupportURL=https://github.com/H0yeR404/weims-vgpu/issues
DefaultDirName={localappdata}\Programs\Weims Manager
DefaultGroupName=Weims Manager
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19041
OutputDir=artifacts\release
OutputBaseFilename=Weims-Manager-1.5.0-Setup-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=Weims.Manager\Assets\weims.ico
LicenseFile=..\LICENSE
UninstallDisplayIcon={app}\Weims.Manager.exe
CloseApplications=yes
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
Name: "{group}\Weims Manager"; Filename: "{app}\Weims.Manager.exe"; IconFilename: "{app}\Weims.Manager.exe"
Name: "{autodesktop}\Weims Manager"; Filename: "{app}\Weims.Manager.exe"; IconFilename: "{app}\Weims.Manager.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Weims.Manager.exe"; Description: "{cm:LaunchProgram,Weims Manager}"; Flags: nowait postinstall skipifsilent

; User preferences, downloaded runtimes and VM files are intentionally not owned by uninstall.
[UninstallRun]
; A Guest Tools broker has no window to close and would keep its file locked. Ending it does not affect a VM.
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM Weims.Broker.exe"; Flags: runhidden; RunOnceId: "StopBroker"
; A USB forwarder gives its device back as it ends: its elevated helper, which this unelevated setup cannot end
; itself, then puts Windows' drivers back and exits.
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM Weims.Usb.exe"; Flags: runhidden; RunOnceId: "StopUsb"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Weims.Broker.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Weims.Usb.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  { taskkill answers 0 when it ended a forwarder: its helper restores the device and exits within seconds. }
  if Code = 0 then Sleep(5000);
  Result := '';
end;

