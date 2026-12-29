#ifndef AppVersion
  #error Supply /DAppVersion=<Version> from GLIDE\Glide.Windows.csproj
#endif

[Setup]
AppId={{A1F2BE30-0371-4B53-A3CE-0A6B17029416}
AppName=Glide
AppVersion={#AppVersion}
AppPublisher=Yajat Arora
DefaultDirName={autopf}\Glide
DefaultGroupName=Glide
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=..\GLIDE\Resources\AppIcon.ico
UninstallDisplayIcon={app}\Glide.exe,0
OutputDir=..\artifacts
OutputBaseFilename=Glide-Setup-v{#AppVersion}-win-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; Flags: unchecked

[Files]
Source: "..\artifacts\staging\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Glide"; Filename: "{app}\Glide.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\Glide"; Filename: "{app}\Glide.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Glide.exe"; WorkingDir: "{app}"; Description: "Launch Glide"; Flags: nowait postinstall skipifsilent
