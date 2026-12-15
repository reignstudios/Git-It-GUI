[Setup]
AppId=com.reignstudios.GitItGUI
AppName=Git-It-GUI
AppVersion={#AppVersion}
AppPublisher=Reign-Studios
VersionInfoVersion={#NumericVersion}
ArchitecturesAllowed={#Architecture}
ArchitecturesInstallIn64BitMode={#Architecture}
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Git-It-GUI
DisableProgramGroupPage=yes
SetupIconFile=..\GitItGUI.UI\Images\AppIcon.ico
UninstallDisplayIcon={app}\GitItGUI.UI.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Git-It-GUI"; Filename: "{app}\GitItGUI.UI.exe"
Name: "{userdesktop}\Git-It-GUI"; Filename: "{app}\GitItGUI.UI.exe"; Tasks: desktopicon
