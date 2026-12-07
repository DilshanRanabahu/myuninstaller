; Install wizard for MyUninstaller. Build with installer\build.ps1, which publishes the app first.
; The app's own manifest asks for administrator rights, so it always opens elevated,
; from the wizard's last page, the Start menu or the desktop.

#define AppName "MyUninstaller"
#define AppVersion GetVersionNumbersString("..\dist\publish\MyUninstaller.exe")
#define AppExe "MyUninstaller.exe"

[Setup]
; Never change AppId: Windows uses it to recognize updates and the uninstall entry.
AppId={{A71D1B43-D295-4C9A-8789-C159F2EAB5B3}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=MyUninstaller
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
; Program Files needs admin, and the app runs as admin anyway.
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 2004 or newer (the Store app API)
MinVersion=10.0.19041
WizardStyle=modern
SetupIconFile=..\src\MyUninstaller\Assets\app.ico
Compression=lzma2/ultra64
SolidCompression=yes
OutputDir=..\dist
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
; Close a running copy before replacing it on an update.
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\dist\publish\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; shellexec lets Windows read the app's manifest. The wizard already runs as admin, so no second prompt.
Filename: "{app}\{#AppExe}"; Description: "Open {#AppName}"; Flags: nowait postinstall skipifsilent shellexec

; History, registry backups, install records and settings in %LOCALAPPDATA%\MyUninstaller are
; kept on uninstall on purpose: the registry backups are the user's way back.
