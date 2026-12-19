#ifndef CandidateDir
  #error Pass the absolute path to the verified win-x64 publish directory.
#endif
#ifndef OutputDirectory
  #error Pass the absolute path to the installer output directory.
#endif
#ifndef AppVersion
  #error Pass the Shotlink version from Shotlink.Desktop.dll.
#endif

[Setup]
AppId=Shotlink.Desktop
AppName=Shotlink
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\Shotlink
DefaultGroupName=Shotlink
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
OutputDir={#OutputDirectory}
OutputBaseFilename=Shotlink-{#AppVersion}-win-x64-Setup
Compression=lzma2
SolidCompression=yes
UninstallDisplayIcon={app}\Shotlink.Desktop.exe
CloseApplications=yes
RestartApplications=no

[Files]
Source: "{#CandidateDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Shotlink"; Filename: "{app}\Shotlink.Desktop.exe"; WorkingDir: "{app}"
