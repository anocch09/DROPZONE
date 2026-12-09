#ifndef MyAppPublisher
  #define MyAppPublisher "DROPZONE"
#endif

#define MyAppName "DROPZONE"
#define MyAppVersion "1.0.0"
#define MyAppExeName "DROPZONE.exe"
#define FirewallUdpRule "DROPZONE Discovery (UDP 45820)"
#define FirewallTcpRule "DROPZONE Transfer (TCP Application)"

[Setup]
AppId={{8D6B8E5C-4D32-4A9F-B9A1-2F0A9A6B7C11}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
OutputDir=output
OutputBaseFilename=DROPZONE-Setup-{#MyAppVersion}-win-x64
SetupIconFile=..\DROPZONE\Resources\Icons\Dropzone.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}.0
VersionInfoDescription={#MyAppName} Windows Installer
VersionInfoCopyright=Copyright (C) 2026 {#MyAppPublisher}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#ifdef SignInstaller
SignTool=dropzone_signtool
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "firewallrule"; Description: "Allow DROPZONE local network discovery and encrypted transfers (Private & Domain networks)"; GroupDescription: "Network:"

[Files]
Source: "..\DROPZONE\bin\Release\net10.0-windows\win-x64\publish\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
; Remove any previous/legacy rules so reinstalls remain clean and idempotent
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""{#FirewallUdpRule}"""; Flags: runhidden; Tasks: firewallrule
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""DROPZONE Transfer (TCP 45821)"""; Flags: runhidden; Tasks: firewallrule
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""{#FirewallTcpRule}"""; Flags: runhidden; Tasks: firewallrule
; Allow UDP discovery port 45820 strictly for DROPZONE.exe on Private and Domain profiles
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""{#FirewallUdpRule}"" dir=in action=allow program=""{app}\{#MyAppExeName}"" protocol=UDP localport=45820 profile=private,domain enable=yes"; Flags: runhidden; Tasks: firewallrule
; Allow inbound TCP for DROPZONE.exe (supports default port 45821 and ephemeral TCP fallback ports) on Private and Domain profiles
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""{#FirewallTcpRule}"" dir=in action=allow program=""{app}\{#MyAppExeName}"" protocol=TCP profile=private,domain enable=yes"; Flags: runhidden; Tasks: firewallrule
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""{#FirewallUdpRule}"""; Flags: runhidden; RunOnceId: "DelDropzoneUdpRule"
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""{#FirewallTcpRule}"""; Flags: runhidden; RunOnceId: "DelDropzoneTcpRule"
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""DROPZONE Transfer (TCP 45821)"""; Flags: runhidden; RunOnceId: "DelDropzoneLegacyTcpRule"
