#define MyAppName "Upskill"
#define MyAppVersion "4.0.1"
#define MyAppPublisher "pratik-blob"
#define MyAppURL "https://github.com/pratik-jetani-blobstation/app"
#define MyAppExeName "WorklogDesktop.exe"

[Setup]
AppId={{8D6E41A2-7F2B-4E19-9A4C-5E1B2A3C4D5E}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
DefaultDirName={localappdata}\WorklogDesktop
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
SetupIconFile=..\src\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
OutputDir=..\dist
OutputBaseFilename=WorklogDesktop-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=force

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &Desktop shortcut"; GroupDescription: "Additional shortcuts:"
Name: "startup"; Description: "Start automatically when Windows starts (recommended)"; GroupDescription: "Startup:"

[Files]
Source: "..\build\WorklogDesktop.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon
Name: "{userstartup}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--minimized"; Tasks: startup

[InstallDelete]
Type: files; Name: "{userstartup}\WorklogDesktop.lnk"
Type: files; Name: "{userstartup}\Worklog Desktop.lnk"
Type: files; Name: "{autodesktop}\Worklog Desktop.lnk"

[Run]
Filename: "schtasks.exe"; Parameters: "/Delete /TN ""WorklogDesktop"" /F"; Flags: runhidden; StatusMsg: "Cleaning legacy background tasks..."
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; Parameters: "--minimized"; Flags: nowait skipifnotsilent
