; ==============================================================================
; SW-Specification: Production Inno Setup 6 Installer Script
; Pure White-Label Architecture (No hardcoded personal or corporate brand names)
; Compatible with SolidWorks 2020 SP5.0 - 2026+
; ==============================================================================

#define MyAppName "SW-Specification"
#ifndef AppVersion
#define AppVersion "1.0.0-alpha"
#endif
#define MyAppPublisher "Open Source Community"
#define MyAppURL "https://github.com/DJEscHGL/sw-spec"
#define MyAppExeName "SWSpec.App.exe"

#ifndef SourceDir
#define SourceDir "..\..\publish"
#endif

#ifndef OutputDir
#define OutputDir "..\..\dist"
#endif

#ifndef RepoRoot
#define RepoRoot "..\.."
#endif

[Setup]
; Unique application GUID for Inno Setup (do NOT change across versions)
AppId={{B42E7A31-4F16-4C59-97C5-813FE7D51D62}}
AppName={#MyAppName}
AppVersion={#AppVersion}
AppVerName={#MyAppName} {#AppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\SWSpec
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
LicenseFile={#RepoRoot}\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=SWSpec_Setup
SetupIconFile={#RepoRoot}\src\SWSpec.UI\Assets\Icons\SWSpec.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
UninstallDisplayIcon={app}\{#MyAppExeName}
ChangesAssociations=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; 1. GOST 2.304-81 Type A Font installation into Windows Fonts directory
Source: "{#RepoRoot}\templates\fonts\GOST-TypeA.ttf"; DestDir: "{autofonts}"; FontInstall: "ГОСТ тип А"; Flags: onlyifdoesntexist uninsneveruninstall

; 2. Application binaries, libraries, runtime configs, and static templates (overwritten on update)
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "config\profiles\*,config\user_settings.json,*.pdb,*.log,*.bak"

; 3. Configuration templates, default groups, materials, property mappings, settings (overwritten on update)
Source: "{#RepoRoot}\config\groups.json"; DestDir: "{app}\config"; Flags: ignoreversion
Source: "{#RepoRoot}\config\materials.json"; DestDir: "{app}\config"; Flags: ignoreversion
Source: "{#RepoRoot}\config\property_mappings.json"; DestDir: "{app}\config"; Flags: ignoreversion
Source: "{#RepoRoot}\config\settings.json"; DestDir: "{app}\config"; Flags: ignoreversion
Source: "{#RepoRoot}\config\i18n\*"; DestDir: "{app}\config\i18n"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RepoRoot}\config\templates\*"; DestDir: "{app}\config\templates"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RepoRoot}\templates\*"; DestDir: "{app}\templates"; Flags: ignoreversion recursesubdirs createallsubdirs

; 4. User profiles and settings (CRITICAL: Protected with onlyifdoesntexist - NEVER overwritten on update!)
Source: "{#RepoRoot}\config\profiles\*"; DestDir: "{app}\config\profiles"; Flags: onlyifdoesntexist createallsubdirs recursesubdirs
Source: "{#RepoRoot}\config\user_settings.json"; DestDir: "{app}\config"; Flags: onlyifdoesntexist

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{autoprograms}\{#MyAppName} - Проверить обновления"; Filename: "{app}\SWSpec.Updater.exe"; IconFilename: "{app}\SWSpec.Updater.exe"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; IconFilename: "{app}\{#MyAppExeName}"

[Run]
; Auto-register SolidWorks Add-In in Windows registry during installation
Filename: "{app}\{#MyAppExeName}"; Parameters: "--register-addin"; Flags: runhidden waituntilterminated; StatusMsg: "Регистрация надстройки SolidWorks..."
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Auto-unregister SolidWorks Add-In from Windows registry before uninstalling
Filename: "{app}\{#MyAppExeName}"; Parameters: "--unregister-addin"; Flags: runhidden waituntilterminated
