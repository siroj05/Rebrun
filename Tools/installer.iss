; Test installer for the Windows build (Inno Setup 6). Build/Windows must exist (RTS > Build Windows Player,
; after Tools/package_recoil_release.py). Compile: "ISCC.exe Tools\installer.iss" -> Build\Installer\*.exe
; Rename the game here and in Project Settings > Player (Product Name) when it gets a real name.
#define GameName "RTS Experimental"
#define GameVersion "0.1-test"
#define GameExe "experimental.exe"
; A package made with "package_recoil_release.py lokal" stays on the developer's PC (GPL: engine source not public yet).
#if FileExists(SourcePath + "..\Build\Windows\experimental_Data\StreamingAssets\Recoil\LOCAL-BUILD-DO-NOT-SHARE.txt")
  #error This is a local build. Publish the engine source and package again without "lokal" first.
#endif

[Setup]
AppId={{6E0B3B52-6C4B-4D3A-9A0E-7A1E3C2F9B11}
AppName={#GameName}
AppVersion={#GameVersion}
DefaultDirName={autopf}\{#GameName}
DefaultGroupName={#GameName}
OutputDir=..\Build\Installer
OutputBaseFilename=RTS-Experimental-Setup-{#GameVersion}
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
PrivilegesRequiredOverridesAllowed=dialog
UninstallDisplayIcon={app}\{#GameExe}

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\Build\Windows\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*_BurstDebugInformation_DoNotShip\*,*_BackUpThisFolder_ButDontShipItWithYourGame\*"

Source: "..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#GameName}"; Filename: "{app}\{#GameExe}"
Name: "{group}\{cm:UninstallProgram,{#GameName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#GameName}"; Filename: "{app}\{#GameExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#GameExe}"; Description: "{cm:LaunchProgram,{#GameName}}"; Flags: nowait postinstall skipifsilent
