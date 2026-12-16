#define MyAppName "NewYearFireworks"
#define MyAppVersion "1.0.0-rc1"

[Setup]
AppId={{9349E0F9-21AC-44EB-84AE-236FE595C6C3}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=Arena76
DefaultDirName={localappdata}\Programs\NewYearFireworks
DefaultGroupName=NewYearFireworks
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=NewYearFireworks-Setup-1.0.0-rc1
SetupIconFile=..\Assets\NewYearFireworks.ico
UninstallDisplayIcon={app}\NewYearFireworks.exe
AppMutex=Local\NewYearFireworks-controller
CloseApplications=yes
RestartApplications=no
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\bin\Release\NewYearFireworks.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\bin\Release\NewYearFireworks.exe.config"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\NewYearFireworks\NewYearFireworks"; Filename: "{app}\NewYearFireworks.exe"; WorkingDir: "{app}"
Name: "{userprograms}\NewYearFireworks\{cm:UninstallProgram,NewYearFireworks}"; Filename: "{uninstallexe}"
Name: "{userdesktop}\NewYearFireworks"; Filename: "{app}\NewYearFireworks.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\NewYearFireworks.exe"; Description: "{cm:LaunchProgram,NewYearFireworks}"; Flags: nowait postinstall skipifsilent unchecked

[UninstallRun]
Filename: "{app}\NewYearFireworks.exe"; Parameters: "--remove-autostart"; Flags: waituntilterminated skipifdoesntexist; RunOnceId: "RemoveNewYearFireworksTask"

[Code]
function HasNet48: Boolean;
var
  Release: Cardinal;
begin
  Result := False;
  if RegQueryDWordValue(HKLM32, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) then
    Result := Release >= 528040;
  if not Result and IsWin64 then
    if RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) then
      Result := Release >= 528040;
end;

function InitializeSetup: Boolean;
begin
  Result := HasNet48;
  if not Result then
    MsgBox('NewYearFireworks requires Microsoft .NET Framework 4.8 or newer. Install it from https://dotnet.microsoft.com/download/dotnet-framework and run Setup again.', mbError, MB_OK);
end;
